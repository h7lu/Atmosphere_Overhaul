using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public struct VortexForcing
    {
        public float X, Z;
        public float CoreRadius;
        public float RingRadius;
        public float SinkRadius;
        public float MaxWind;
        public float InflowPeak;
        public float InflowPeakRadius;
        public float OuterDropPa;
        public float Strength;
        public float Spin;
    }

        public struct BeamForcing
    {
        public float X, Z;
        public float CoreRadius;
        public float BurnRadius;
        public float CoreCelsius, EdgeCelsius, GroundCelsius;
        public float UpdraftWind;
        public int AgeTicks;
        public int OnsetTicks;
    }

        public struct ShaftForcing
    {
        public int X0, Z0;
        public float Speed;
    }

        public static class LocalForcing
    {
        private const float GasConstant = 287f;
        public const int OxygenBurnTicks = 2;

                public static void VortexAt(in VortexForcing v, float x, float z, float density, out float vx, out float vz, out float dpPa)
        {
            float dx = x - v.X, dz = z - v.Z;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            float s = Mathf.Clamp01(v.Strength);
            float vmax = v.MaxWind * s;
            float rc = Mathf.Max(0.5f, v.CoreRadius);
            float vt = r < rc ? vmax * r / rc : vmax * Mathf.Pow(rc / Mathf.Max(rc, r), 0.7f);

            float rp = Mathf.Max(0.5f, v.InflowPeakRadius);
            float vin = v.InflowPeak * s * (r < rp ? r / rp : Mathf.Sqrt(rp / r));
            float edge = 1f - SmoothStep(0.6f * v.SinkRadius, v.SinkRadius, r);
            vt *= edge;
            float vr = -vin * edge;
            if (r > 1e-3f)
            {
                float ex = dx / r, ez = dz / r;
                vx = v.Spin * vt * -ez + vr * ex;
                vz = v.Spin * vt * ex + vr * ez;
            }
            else { vx = 0f; vz = 0f; }

            float rho = Mathf.Max(0.01f, density);
            float rankine = r < rc
                ? -rho * vmax * vmax * (1f - r * r / (2f * rc * rc))
                : -rho * vmax * vmax * rc * rc / (2f * r * r);
            float ring = Mathf.Max(rc, v.RingRadius), sink = Mathf.Max(ring + 1f, v.SinkRadius);
            float outer = r <= ring ? v.OuterDropPa : r >= sink ? 0f : v.OuterDropPa * (sink - r) / (sink - ring);
            dpPa = rankine - outer * s;
            if (r >= sink) dpPa = 0f;
        }

        private static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-4f, b - a));
            return t * t * (3f - 2f * t);
        }

                public static float VortexOwnership(in VortexForcing v, float r)
        {
            float ring = Mathf.Max(v.CoreRadius, v.RingRadius);
            if (r <= ring) return 1f;
            if (r >= v.SinkRadius) return 0f;
            return Mathf.Lerp(1f, 0.15f, SmoothStep(ring, v.SinkRadius, r));
        }

                public static void BeforeStep(LocalAtmosphereEngine e, BeamForcing[] beams, int beamCount, float[] tempDeltas, int elapsedTicks)
        {
            if (beams == null || beamCount <= 0 || tempDeltas == null) return;
            float[] t = e.Temperature.Read, mask = e.ObstacleMask;
            float burnShare = 1f - Mathf.Exp(-elapsedTicks / 120f);
            for (int b = 0; b < beamCount; b++)
            {
                BeamForcing beam = beams[b];
                Bounds(e, beam.X, beam.Z, beam.BurnRadius, out int x0, out int x1, out int z0, out int z1);
                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float r = Distance(x, z, beam.X, beam.Z);
                    int i = z * e.Width + x;
                    if (r > beam.BurnRadius || mask[i] <= 0f) continue;
                    float target, share;
                    if (r <= beam.CoreRadius) { target = beam.CoreCelsius; share = 1f; }
                    else
                    {
                        float f = (beam.BurnRadius - r) / Mathf.Max(0.5f, beam.BurnRadius - beam.CoreRadius);
                        target = beam.EdgeCelsius * f * f; share = burnShare;
                    }
                    float cur = t[i] + tempDeltas[i];
                    if (target > cur) tempDeltas[i] += (target - cur) * share;
                }
            }
        }

                public static void AfterSolve(LocalAtmosphereEngine e, LocalAtmosphereSettings s,
            VortexForcing[] vortices, int vortexCount, BeamForcing[] beams, int beamCount, int elapsedTicks)
        {
            float[] vxF = e.VelocityX.Read, vzF = e.VelocityZ.Read, mask = e.ObstacleMask, roof = e.RoofMask, t = e.Temperature.Read;
            float[] stored = e.StoredPressurePa;
            float maxWind = s != null ? s.MaxWindSpeed : LocalAtmosphereSettings.DefaultMaxWindSpeedMetersPerSecond;
            float outerShare = 1f - Mathf.Pow(1f - 0.35f, elapsedTicks / 30f);
            float ambientCelsius = s != null ? s.AmbientTemperatureCelsius : 15f;
            float ambientDensity = 1.2f * e.AmbientSurfacePressurePa / 101325f;
            for (int k = 0; k < vortexCount; k++)
            {
                VortexForcing v = vortices[k];
                if (v.Strength <= 0f) continue;
                float ring = Mathf.Max(v.CoreRadius, v.RingRadius);
                float reach = v.SinkRadius;
                Bounds(e, v.X, v.Z, reach, out int x0, out int x1, out int z0, out int z1);
                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float r = Distance(x, z, v.X, v.Z);
                    int i = z * e.Width + x;
                    if (r > reach || mask[i] <= 0f || roof[i] > 0.5f) continue;
                    float density = Density(e, i);
                    VortexAt(v, x, z, density, out float tx, out float tz, out float dp);
                    float w30 = VortexOwnership(v, r);
                    float w = w30 >= 1f ? 1f : 1f - Mathf.Pow(1f - w30, elapsedTicks / 30f);
                    if (w > 0f)
                    {
                        float speed = Mathf.Sqrt(tx * tx + tz * tz);
                        if (speed > maxWind) { tx *= maxWind / speed; tz *= maxWind / speed; }
                        vxF[i] += (tx - vxF[i]) * w;
                        vzF[i] += (tz - vzF[i]) * w;

                        t[i] += (ambientCelsius - t[i]) * w;
                    }
                    if (stored == null) continue;
                    float pw = r <= ring ? 1f : outerShare;
                    stored[i] += (dp - stored[i]) * pw;
                }
            }
            for (int b = 0; b < beamCount; b++)
            {
                BeamForcing beam = beams[b];
                bool low = beam.AgeTicks >= beam.OnsetTicks && stored != null;

                int burn = Mathf.Max(0, beam.AgeTicks) / OxygenBurnTicks - Mathf.Max(0, beam.AgeTicks - elapsedTicks) / OxygenBurnTicks;
                Bounds(e, beam.X, beam.Z, beam.BurnRadius, out int x0, out int x1, out int z0, out int z1);
                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float r = Distance(x, z, beam.X, beam.Z);
                    int i = z * e.Width + x;
                    if (r > beam.BurnRadius || mask[i] <= 0f) continue;
                    if (r <= beam.CoreRadius)
                    {
                        if (t[i] < beam.CoreCelsius) t[i] = beam.CoreCelsius;
                        if (e.GroundTemperature != null && e.GroundTemperature[i] < beam.GroundCelsius) e.GroundTemperature[i] = beam.GroundCelsius;
                        e.Oxygen.Read[i] = 0;
                    }
                    else if (e.Oxygen.Read[i] > 0 && burn > 0)
                        e.Oxygen.Read[i] = (byte)Mathf.Max(0, e.Oxygen.Read[i] - burn);
                    if (!low || roof[i] > 0.5f) continue;

                    float rc = Mathf.Max(1f, beam.CoreRadius);
                    if (r > 0.5f)
                    {
                        float inflow = Mathf.Min(maxWind, beam.UpdraftWind * Mathf.Min(1f, rc / r) * Mathf.Min(1f, r / rc));
                        float wIn = r <= beam.BurnRadius * 0.8f ? 1f : (beam.BurnRadius - r) / (beam.BurnRadius * 0.2f);
                        float ux = -(x - beam.X) / r * inflow, uz = -(z - beam.Z) / r * inflow;
                        vxF[i] += (ux - vxF[i]) * wIn;
                        vzF[i] += (uz - vzF[i]) * wIn;
                    }

                    float deficit = 0.5f * ambientDensity * beam.UpdraftWind * beam.UpdraftWind;
                    float target = r < rc ? -deficit : -deficit * rc * rc / (r * r);
                    stored[i] += (target - stored[i]) * (r < rc ? 1f : outerShare);
                }
            }
        }

        internal const int ShaftFieldDepth = 2;
                internal const int ShaftSize = 4;
                internal static float ShaftWindBlend = 1f;
                internal const float ShaftPassivePressureShare = 0.5f, ShaftPassiveBaseExchange = 0.04f, ShaftPassiveStackExchange = 0.2f, ShaftPassiveMaxExchange = 0.3f;
                internal const float ShaftFanExchange = 0.6f;

                internal static bool IsShaftJet(int x, int z, int x0, int z0)
        {
            int dx = x < x0 ? -1 : x > x0 + ShaftSize - 1 ? 1 : 0, dz = z < z0 ? -1 : z > z0 + ShaftSize - 1 ? 1 : 0;
            return (dx == 0 && dz != 0 && x - x0 >= 1 && x - x0 <= ShaftSize - 2) || (dz == 0 && dx != 0 && z - z0 >= 1 && z - z0 <= ShaftSize - 2);
        }

                public static void ShaftVolumeSources(LocalAtmosphereEngine e, LocalAtmosphereSettings s, ShaftForcing[] shafts, int count,
            int elapsedTicks, float stepFraction)
        {
            if (shafts == null || count <= 0 || s == null || s.TimeStep <= 0f || s.PressureAccelerationScale <= 0f) return;
            float[] mask = e.ObstacleMask;
            var sources = shaftSources; var sinks = shaftSinks;
            for (int k = 0; k < count; k++)
            {
                ShaftForcing f = shafts[k];
                float speed = Mathf.Min(s.MaxWindSpeed, f.Speed);
                if (speed <= 0f) continue;
                sources.Clear(); sinks.Clear();
                int xa = Mathf.Max(1, f.X0 - ShaftFieldDepth), xb = Mathf.Min(e.Width - 2, f.X0 + ShaftSize - 1 + ShaftFieldDepth);
                int za = Mathf.Max(1, f.Z0 - ShaftFieldDepth), zb = Mathf.Min(e.Height - 2, f.Z0 + ShaftSize - 1 + ShaftFieldDepth);
                for (int z = za; z <= zb; z++)
                for (int x = xa; x <= xb; x++)
                {
                    int dx = x < f.X0 ? -1 : x > f.X0 + ShaftSize - 1 ? 1 : 0, dz = z < f.Z0 ? -1 : z > f.Z0 + ShaftSize - 1 ? 1 : 0;
                    if (dx == 0 && dz == 0) continue;
                    int i = z * e.Width + x;
                    if (mask[i] <= 0f || !e.IsAirMoverPortOpen(i)) continue;
                    if (IsShaftJet(x, z, f.X0, f.Z0))
                    {
                        bool mouth = x == f.X0 - 1 || x == f.X0 + ShaftSize || z == f.Z0 - 1 || z == f.Z0 + ShaftSize;
                        if (mouth) sources.Add(i);
                    }
                    else if (dx != 0 && dz != 0) sinks.Add(i);
                }
                if (sources.Count == 0 || sinks.Count == 0) continue;

                float volumes = speed * s.TimeStep * stepFraction * ShaftSourceScale;
                float rate = volumes / s.TimeStep / s.PressureAccelerationScale / sinks.Count;
                for (int a = 0; a < sources.Count; a++)
                    for (int b = 0; b < sinks.Count; b++) e.AddAirMoverVolumeRate(sinks[b], sources[a], rate);
            }
        }

                internal static float ShaftSourceScale = 1f;
        [System.ThreadStatic] private static System.Collections.Generic.List<int> shaftSourcesStore, shaftSinksStore;
        private static System.Collections.Generic.List<int> shaftSources { get { return shaftSourcesStore ?? (shaftSourcesStore = new System.Collections.Generic.List<int>(16)); } }
        private static System.Collections.Generic.List<int> shaftSinks { get { return shaftSinksStore ?? (shaftSinksStore = new System.Collections.Generic.List<int>(48)); } }

                public static void ApplyShafts(LocalAtmosphereEngine e, LocalAtmosphereSettings s, ShaftForcing[] shafts, int count, int elapsedTicks)
        {
            if (shafts == null || count <= 0 || s == null) return;
            float[] vxF = e.VelocityX.Read, vzF = e.VelocityZ.Read, mask = e.ObstacleMask, t = e.Temperature.Read;
            float[] stored = e.StoredPressurePa;
            float ambientT = s.AmbientTemperatureCelsius;
            float ambientVapor = e.RelativeHumidityToAbsoluteVapor(ambientT, Mathf.Clamp01(s.AmbientRelativeHumidity), s);
            float ambientO2 = s.OxygenPercent;
            float maxWind = s.MaxWindSpeed;
            float steps = elapsedTicks / 30f;
            float passivePressure = 1f - Mathf.Pow(1f - ShaftPassivePressureShare, steps);
            float windBlend = 1f - Mathf.Pow(1f - ShaftWindBlend, steps);
            for (int k = 0; k < count; k++)
            {
                ShaftForcing f = shafts[k];
                bool powered = f.Speed > 0f;
                float speed = Mathf.Min(maxWind, f.Speed);
                int xa = Mathf.Max(1, f.X0 - ShaftFieldDepth), xb = Mathf.Min(e.Width - 2, f.X0 + ShaftSize - 1 + ShaftFieldDepth);
                int za = Mathf.Max(1, f.Z0 - ShaftFieldDepth), zb = Mathf.Min(e.Height - 2, f.Z0 + ShaftSize - 1 + ShaftFieldDepth);
                for (int z = za; z <= zb; z++)
                for (int x = xa; x <= xb; x++)
                {
                    int dx = x < f.X0 ? -1 : x > f.X0 + ShaftSize - 1 ? 1 : 0, dz = z < f.Z0 ? -1 : z > f.Z0 + ShaftSize - 1 ? 1 : 0;
                    if (dx == 0 && dz == 0) continue;
                    int i = z * e.Width + x;
                    if (mask[i] <= 0f) continue;

                    if (stored != null) stored[i] *= 1f - passivePressure;
                    float w;
                    if (powered && IsShaftJet(x, z, f.X0, f.Z0))
                    {

                        w = 1f;
                        vxF[i] += (dx * speed - vxF[i]) * windBlend;
                        vzF[i] += (dz * speed - vzF[i]) * windBlend;
                    }
                    else
                    {
                        float warm = t[i] - ambientT;
                        float w30 = ShaftPassiveBaseExchange + (warm > 0f ? ShaftPassiveStackExchange * Mathf.Sqrt(warm / 20f) : 0f);
                        w30 = powered ? ShaftFanExchange : Mathf.Min(ShaftPassiveMaxExchange, w30);
                        w = 1f - Mathf.Pow(1f - w30, steps);
                    }
                    e.BlendCellTowardAmbient(i, w, ambientT, ambientVapor, ambientO2, s);
                }
            }
        }

        private static float Density(LocalAtmosphereEngine e, int i)
        {
            float pAbs = Mathf.Max(0f, e.AmbientSurfacePressurePa + e.StoredPressureAt(i));
            return pAbs / (GasConstant * Mathf.Max(150f, e.Temperature.Read[i] + 273.15f));
        }

        private static float Distance(int x, int z, float cx, float cz)
        {
            float dx = x - cx, dz = z - cz;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static void Bounds(LocalAtmosphereEngine e, float cx, float cz, float radius, out int x0, out int x1, out int z0, out int z1)
        {
            x0 = Mathf.Max(1, Mathf.FloorToInt(cx - radius)); x1 = Mathf.Min(e.Width - 2, Mathf.CeilToInt(cx + radius));
            z0 = Mathf.Max(1, Mathf.FloorToInt(cz - radius)); z1 = Mathf.Min(e.Height - 2, Mathf.CeilToInt(cz + radius));
        }
    }
}
