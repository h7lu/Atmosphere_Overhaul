using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed class JetTransport
    {
        public sealed class Source
        {
            public int Inlet, Outlet;
            public float Volumes, Speed, Temperature, Oxygen, Water, PressureHead;
            public Vector2 Direction;

            internal LocalAtmosphereEngine.NozzleEnd InletEnd, OutletEnd;
            internal int InletComponent, OutletComponent;
            internal int[] Path;
            public float AcceptedVolumes, AcceptedWater;
        }

        private readonly Dictionary<int, float> demand = new Dictionary<int, float>();
        private readonly Dictionary<int, float> oxygen = new Dictionary<int, float>();
        public readonly HashSet<int> Touched = new HashSet<int>();

        public readonly Dictionary<long, float> GasExchanges = new Dictionary<long, float>();
        public int LastSubsteps { get; private set; }

        public void Advance(LocalAtmosphereEngine engine, LocalAtmosphereSettings settings, IList<Source> sources, bool applyMomentumAndVolume = true)
        {
            Touched.Clear(); demand.Clear(); oxygen.Clear(); GasExchanges.Clear();
            float maxSpeed = 0f;
            foreach (Source s in sources)
            {
                s.AcceptedVolumes = s.AcceptedWater = 0f;
                AddDemand(s.Inlet, s.Volumes); AddDemand(s.Outlet, s.Volumes);
                maxSpeed = Mathf.Max(maxSpeed, s.Speed);
                s.Path = BuildPath(engine, s.Outlet, s.Direction,
                    Math.Min(128, Math.Max(2, (int)Math.Ceiling(s.Speed * settings.TimeStep) + 2)));
                foreach (int i in s.Path) Touched.Add(i);
                Touched.Add(s.Inlet);
            }
            float maxDemand = 0f;
            foreach (float d in demand.Values) maxDemand = Mathf.Max(maxDemand, d);

            LastSubsteps = Math.Min(512, Math.Max(1, (int)Math.Ceiling(Math.Max(
                maxSpeed * settings.TimeStep * 2f, maxDemand * 2f))));
            foreach (int i in Touched) oxygen[i] = engine.Oxygen.Read[i];
            for (int n = 0; n < LastSubsteps; n++)
            {
                foreach (Source s in sources)
                {
                    if (s.Path.Length < 2 || s.Volumes <= 0f) continue;
                    float requested = s.Volumes / LastSubsteps;
                    float v = AirMoverTransport.LimitedVolumes(requested,
                        demand[s.Inlet] / LastSubsteps, demand[s.Outlet] / LastSubsteps);
                    float f = AirMoverTransport.MixingFraction(v);
                    int b = s.Outlet;
                    engine.Temperature.Read[b] = AirMoverTransport.Mix(engine.Temperature.Read[b], s.Temperature, f);
                    engine.Moisture.Read[b] = AirMoverTransport.Mix(engine.Moisture.Read[b], engine.Moisture.Read[s.Inlet], f);
                    engine.Mist.Read[b] = AirMoverTransport.Mix(engine.Mist.Read[b], engine.Mist.Read[s.Inlet], f);
                    oxygen[b] = AirMoverTransport.Mix(oxygen[b], s.Oxygen, f);
                    if (applyMomentumAndVolume)
                    {
                        engine.VelocityX.Read[b] = AirMoverTransport.Mix(engine.VelocityX.Read[b], s.Direction.x * s.Speed, f);
                        engine.VelocityZ.Read[b] = AirMoverTransport.Mix(engine.VelocityZ.Read[b], s.Direction.y * s.Speed, f);
                    }
                    float water = s.Water * (v / s.Volumes);
                    engine.Moisture.Read[b] += water;
                    s.AcceptedVolumes += v; s.AcceptedWater += water;
                    float exchange = Mathf.Min(0.5f, s.Speed * settings.TimeStep / LastSubsteps);

                    for (int k = s.Path.Length - 2; k >= 0; k--)
                    {
                        int a = s.Path[k], c = s.Path[k + 1];
                        Exchange(engine.Temperature.Read, a, c, exchange);
                        Exchange(engine.Moisture.Read, a, c, exchange);
                        Exchange(engine.Mist.Read, a, c, exchange);
                        if (applyMomentumAndVolume)
                        {
                            Exchange(engine.VelocityX.Read, a, c, exchange);
                            Exchange(engine.VelocityZ.Read, a, c, exchange);
                        }
                        float delta = (oxygen[a] - oxygen[c]) * exchange;
                        oxygen[a] -= delta; oxygen[c] += delta;
                        long key = ((long)Math.Min(a, c) << 32) | (uint)Math.Max(a, c);
                        float previous; GasExchanges.TryGetValue(key, out previous);
                        GasExchanges[key] = 0.5f * (1f - (1f - 2f * previous) * (1f - 2f * exchange));
                    }
                }
            }
            foreach (int i in Touched)
            {
                engine.Oxygen.Read[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(oxygen[i]), 0, 100);
                engine.RelativeHumidity.Read[i] = Mathf.Clamp01(engine.Moisture.Read[i]
                    / AtmosphereThermodynamicKernel.VaporCapacity(engine.Temperature.Read[i], settings));
            }
            if (applyMomentumAndVolume && settings.TimeStep > 0f && settings.PressureAccelerationScale > 0f)
                foreach (Source s in sources)
                    engine.AddAirMoverVolumeRate(s.Inlet, s.Outlet,
                        s.AcceptedVolumes / (settings.TimeStep * settings.PressureAccelerationScale));
        }

        public static void Exchange(float[] field, int a, int b, float fraction)
        {
            float delta = (field[a] - field[b]) * fraction;
            field[a] -= delta; field[b] += delta;
        }

        private void AddDemand(int i, float v)
        { float old; demand.TryGetValue(i, out old); demand[i] = old + v; }

        internal static bool HasOpenPath(LocalAtmosphereEngine engine, int start, Vector2 direction)
        { return BuildPath(engine, start, direction, 2).Length > 1; }

        private static int[] BuildPath(LocalAtmosphereEngine engine, int start, Vector2 direction, int length)
        {
            int dx = Math.Abs(direction.x) >= Math.Abs(direction.y) ? Math.Sign(direction.x) : 0;
            int dz = dx == 0 ? Math.Sign(direction.y) : 0;
            var cells = new List<int> { start };
            if (dx == 0 && dz == 0) return cells.ToArray();
            int previous = start;
            for (int n = 1; n < length; n++)
            {
                int x = previous % engine.Width + dx, z = previous / engine.Width + dz;
                if (x <= 0 || z <= 0 || x >= engine.Width - 1 || z >= engine.Height - 1) break;
                int next = z * engine.Width + x;
                if (!engine.IsAirMoverPortOpen(next)) break;
                float face = dx > 0 ? engine.FaceOpenX[previous] : dx < 0 ? engine.FaceOpenX[next]
                    : dz > 0 ? engine.FaceOpenZ[previous] : engine.FaceOpenZ[next];
                if (face <= 0f) break;
                cells.Add(next); previous = next;
            }
            return cells.ToArray();
        }
    }
}
