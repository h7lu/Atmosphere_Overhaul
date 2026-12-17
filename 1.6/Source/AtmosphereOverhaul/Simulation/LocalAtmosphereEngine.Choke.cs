using System;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
                internal static float OpeningDischargeCoefficient = 0.42f;
        private const float ChokeFaceAreaPerVolume = 1f;
        private const float ChokeSkyAreaPerVolume = 0.2f;
        private const float ChokeGamma = 1.4f, ChokeGasConstant = 287f, ChokeFactor = 0.5787f;
        private const float ChokePressureRatio = 0.9f;
                private const float ChokeMinPressurePa = 1000f;
        private const float ChokeMaxRiseFactor = 2f;

        private float[] chokeX, chokeZ, chokeSky;
        private float[] chokeBaseX, chokeBaseZ, chokeBaseSky;
        private bool chokeAny, chokeActive;

        private bool ChokeOn { get { return OpeningDischargeCoefficient > 0f; } }

                private void BeginChoke()
        {
            chokeActive = false;
            if (!ChokeOn) return;
            if (chokeX == null || chokeX.Length != Size)
            {
                chokeX = new float[Size]; chokeZ = new float[Size]; chokeSky = new float[Size];
                chokeBaseX = new float[Size]; chokeBaseZ = new float[Size]; chokeBaseSky = new float[Size];
                for (int i = 0; i < Size; i++) { chokeX[i] = 1f; chokeZ[i] = 1f; chokeSky[i] = 1f; }
            }
            chokeActive = true;
            Array.Copy(FaceOpenX, chokeBaseX, Size);
            Array.Copy(FaceOpenZ, chokeBaseZ, Size);
            if (!chokeAny) return;
            for (int i = 0; i < Size; i++)
            {
                if (chokeX[i] < 1f) FaceOpenX[i] = chokeBaseX[i] * chokeX[i];
                if (chokeZ[i] < 1f) FaceOpenZ[i] = chokeBaseZ[i] * chokeZ[i];
            }
        }

                private void ApplySkyChoke(float[] beta)
        {
            if (!chokeActive) return;
            Array.Copy(beta, chokeBaseSky, Size);
            if (!chokeAny) return;
            for (int i = 0; i < Size; i++) if (chokeSky[i] < 1f) beta[i] = chokeBaseSky[i] * chokeSky[i];
        }

                private float ChokeCap(float pUpAbs, float pDownAbs, float kelvin, float dt, float areaPerVolume)
        {
            if (pUpAbs <= 0f) return 0f;
            if (pDownAbs > ChokePressureRatio * pUpAbs) return float.PositiveInfinity;
            float g = pUpAbs * Mathf.Sqrt(ChokeGamma / (ChokeGasConstant * Mathf.Max(20f, kelvin))) * ChokeFactor;
            return OpeningDischargeCoefficient * g * dt * areaPerVolume / AirDensity;
        }

        private static float NextChoke(float old, float q, float cap)
        {
            float next = q <= cap ? 1f : cap / q;
            return Mathf.Clamp(Mathf.Min(next, old * ChokeMaxRiseFactor), 1e-4f, 1f);
        }

        private int[] chokeCandidate = new int[0];
        private int[] chokeHoleCells = new int[0];
        private int chokeCandidateStamp = int.MinValue;

        private void EnsureChokeCandidates()
        {
            if (chokeCandidateStamp == enclosureStamp && enclosureStamp >= 0) return;
            chokeCandidateStamp = enclosureStamp;
            var faces = new System.Collections.Generic.List<int>();
            var holes = new System.Collections.Generic.List<int>();
            for (int z = 1; z < Height - 1; z++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) continue;
                    if (FaceOpenX[i] > 0f && (enclosureOf[i] != 0 || enclosureOf[i + 1] != 0)) faces.Add(i * 2);
                    if (FaceOpenZ[i] > 0f && (enclosureOf[i] != 0 || enclosureOf[i + Width] != 0)) faces.Add(i * 2 + 1);
                    if (enclosureHole != null && enclosureHole[i]) holes.Add(i);
                }
            chokeCandidate = faces.ToArray();
            chokeHoleCells = holes.ToArray();

            if (chokeX != null) for (int i = 0; i < Size; i++) { chokeX[i] = 1f; chokeZ[i] = 1f; chokeSky[i] = 1f; }
            chokeAny = false;
        }

        // A cache rebuild discards old factors. Reconcile the *represented*
        // operator first, including faces no longer in the candidate list.
        // The RHS already contains the old face contribution from setup or
        // prior updates. Use the actual stored coefficient delta, not an
        // assumed exact product; retain the ordinary signed float32 stores.
        private float RestoreChokeFace(int i, int nb, float[] factors, float[] basis,
            float[] face, float[] velocity, float[] rhs, float h)
        {
            float old = factors[i];
            if (old >= 1f) return 0f;
            float df = basis[i] - face[i];
            face[i] = basis[i];
            if (df != 0f)
            {
                float ubar = 0.5f * (velocity[i] + velocity[nb]);
                rhs[i] -= df * ubar / h;
                if (nb % Width < Width - 1 && nb / Width < Height - 1)
                    rhs[nb] += df * ubar / h;
            }
            return (1f - old) / old;
        }

        private float ReconcileChokeReset(float[] rhs, float[] beta, float h, float[] vx, float[] vz)
        {
            if (chokeCandidateStamp == enclosureStamp && enclosureStamp >= 0) return 0f;
            float changed = 0f;
            // Every factor can only have been written at an interior owner
            // cell. Scan all such cells, not the new (or old) candidate list.
            for (int z = 1; z < Height - 1; z++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    changed = Mathf.Max(changed, RestoreChokeFace(i, i + 1, chokeX, chokeBaseX, FaceOpenX, vx, rhs, h));
                    changed = Mathf.Max(changed, RestoreChokeFace(i, i + Width, chokeZ, chokeBaseZ, FaceOpenZ, vz, rhs, h));
                    float old = chokeSky[i];
                    if (old < 1f)
                    {
                        beta[i] = chokeBaseSky[i];
                        changed = Mathf.Max(changed, (1f - old) / old);
                    }
                }
            // EnsureChokeCandidates now resets factors/cache together with
            // the restored representation. A positive change forces repack
            // even if the subsequent update returns to the prior factor.
            return changed;
        }

        private float UpdateChoke(ReadOnlySpan<float> p, float[] rhs, float[] beta, float h, float dt, float toPascals, float k)
        {
            if (!chokeActive || enclosureOf == null) return 0f;
            float[] vx = VelocityX.Read, vz = VelocityZ.Read, t = Temperature.Read;
            float changed = ReconcileChokeReset(rhs, beta, h, vx, vz);
            EnsureChokeCandidates();
            float ambient = Mathf.Max(0f, AmbientSurfacePressurePa);
            bool any = false;
            int[] cand = chokeCandidate;
            for (int n = 0; n < cand.Length; n++)
            {
                int i = cand[n] >> 1;
                bool axisX = (cand[n] & 1) == 0;
                float b = axisX ? chokeBaseX[i] : chokeBaseZ[i];
                if (b <= 0f) continue;
                int nb = axisX ? i + 1 : i + Width;
                float[] choke = axisX ? chokeX : chokeZ;
                float old = choke[i];
                float[] w = axisX ? vx : vz;
                float ubar = 0.5f * (w[i] + w[nb]);
                float phi = ubar / h + (p[i] - p[nb]);
                int up = phi >= 0f ? i : nb, down = up == i ? nb : i;
                float pUp = ambient + p[up] * toPascals;
                bool downFree = enclosureOf[down] == 0 && RoofMask[down] <= 0.5f;
                float pDown = downFree ? ambient : ambient + p[down] * toPascals;
                float next;
                if (pUp <= ChokeMinPressurePa || pDown > ChokePressureRatio * pUp)
                {
                    if (old >= 1f) continue;
                    next = Mathf.Min(1f, old * ChokeMaxRiseFactor);
                }
                else
                {
                    float cap = ChokeCap(pUp, Mathf.Max(0f, pDown), t[up] + 273.15f, dt, ChokeFaceAreaPerVolume);
                    next = NextChoke(old, k * Mathf.Abs(phi) * b, cap);
                }
                if (next < 1f) any = true;
                if (next == old) continue;
                { float c = old > 0f ? (next - old) / old : 1f; if (c < 0f) c = -c; if (c > changed) changed = c; }
                choke[i] = next;
                float df = b * (next - old);
                (axisX ? FaceOpenX : FaceOpenZ)[i] = b * next;
                rhs[i] -= df * ubar / h;
                int nx = nb % Width, nz = nb / Width;
                if (nx < Width - 1 && nz < Height - 1) rhs[nb] += df * ubar / h;
            }

            int[] holes = chokeHoleCells;
            for (int n = 0; n < holes.Length; n++)
            {
                int i = holes[n];
                float bs = chokeBaseSky[i];
                if (bs <= 0f) continue;
                float cell = Mathf.Max(0f, ambient + p[i] * toPascals);
                bool outward = cell >= ambient;
                float high = outward ? cell : ambient, low = outward ? ambient : cell;
                float old = chokeSky[i];
                float next;
                if (high <= ChokeMinPressurePa || low > ChokePressureRatio * high)
                {
                    if (old >= 1f) continue;
                    next = Mathf.Min(1f, old * ChokeMaxRiseFactor);
                }
                else
                {
                    float cap = ChokeCap(high, low, (outward ? t[i] : -100f) + 273.15f, dt, ChokeSkyAreaPerVolume);
                    next = NextChoke(old, k * Mathf.Abs(p[i]) * bs, cap);
                }
                if (next < 1f) any = true;
                if (next != old) { chokeSky[i] = next; beta[i] = bs * next; float c = old > 0f ? (next - old) / old : 1f; if (c < 0f) c = -c; if (c > changed) changed = c; }
            }
            chokeAny = any;
            return changed;
        }

        private const int JetRadius = 4;
        private readonly System.Collections.Generic.List<int> jetUp = new System.Collections.Generic.List<int>();
        private readonly System.Collections.Generic.List<int> jetDown = new System.Collections.Generic.List<int>();
        private readonly System.Collections.Generic.List<float> jetSpeed = new System.Collections.Generic.List<float>();
        private readonly System.Collections.Generic.List<int> jetSkyCell = new System.Collections.Generic.List<int>();
        private readonly System.Collections.Generic.List<float> jetSkySpeed = new System.Collections.Generic.List<float>();

                private void RecordChokedJets(float[] p, float[] beta, float h, float dt, float toPascals, float k)
        {
            jetUp.Clear(); jetDown.Clear(); jetSpeed.Clear(); jetSkyCell.Clear(); jetSkySpeed.Clear();
            if (!chokeActive || !chokeAny) return;
            float ambient = Mathf.Max(0f, AmbientSurfacePressurePa);
            float reference = AtmosphereColorUtility.StandardPressurePascals;
            float[] vx = VelocityX.Read, vz = VelocityZ.Read;
            int[] cand = chokeCandidate;
            for (int n = 0; n < cand.Length; n++)
            {
                int i = cand[n] >> 1;
                bool axisX = (cand[n] & 1) == 0;
                float c = axisX ? chokeX[i] : chokeZ[i];
                if (c >= 1f) continue;
                float f = axisX ? FaceOpenX[i] : FaceOpenZ[i];
                if (f <= 0f) continue;
                int nb = axisX ? i + 1 : i + Width;
                float[] w = axisX ? vx : vz;
                float phi = 0.5f * (w[i] + w[nb]) / h + (p[i] - p[nb]);
                int up = phi >= 0f ? i : nb, down = up == i ? nb : i;
                float pUp = Mathf.Max(1000f, ambient + p[up] * toPascals);

                float q = k * f * Mathf.Abs(phi);
                jetUp.Add(up); jetDown.Add(down); jetSpeed.Add(q * reference / pUp / dt);
            }
            int[] holes = chokeHoleCells;
            for (int n = 0; n < holes.Length; n++)
            {
                int i = holes[n];
                if (chokeSky[i] >= 1f || beta[i] <= 0f) continue;
                float pCell = Mathf.Max(1000f, ambient + p[i] * toPascals);
                float q = k * beta[i] * Mathf.Abs(p[i]);

                jetSkyCell.Add(p[i] >= 0f ? i : -i - 1); jetSkySpeed.Add(5f * q * reference / pCell / dt);
            }
        }

        private float jetCap = 90f;

        private void RaiseWindToward(int c, float dirX, float dirZ, float target)
        {
            float[] vx = VelocityX.Read, vz = VelocityZ.Read;
            float along = vx[c] * dirX + vz[c] * dirZ;
            if (along >= target) return;
            float x = vx[c] + (target - along) * dirX, z = vz[c] + (target - along) * dirZ;
            float speedSq = x * x + z * z;
            if (speedSq > jetCap * jetCap) { float scale = jetCap / Mathf.Sqrt(speedSq); x *= scale; z *= scale; }
            vx[c] = x; vz[c] = z;
        }

                private void ImprintChokedJets(float maxSpeed)
        {
            if (jetUp.Count == 0 && jetSkyCell.Count == 0) return;
            float cap = maxSpeed > 0f ? maxSpeed : 90f;
            jetCap = cap;
            for (int n = 0; n < jetUp.Count; n++)
            {
                int up = jetUp[n], down = jetDown[n];
                float u = Mathf.Min(cap, jetSpeed[n]);
                if (u <= 0.1f) continue;
                int ux = up % Width, uz = up / Width, dxn = down % Width - ux, dzn = down / Width - uz;
                float fx = ux + 0.5f * dxn, fz = uz + 0.5f * dzn;
                int enc = enclosureOf != null ? enclosureOf[up] : 0;

                for (int dz = -JetRadius; dz <= JetRadius; dz++)
                    for (int dx = -JetRadius; dx <= JetRadius; dx++)
                    {
                        int cx = ux + dx, cz = uz + dz;
                        if (cx <= 0 || cz <= 0 || cx >= Width - 1 || cz >= Height - 1) continue;
                        int c = cz * Width + cx;
                        if (ObstacleMask[c] <= 0f || (enc != 0 && enclosureOf[c] != enc)) continue;
                        float rx = fx - cx, rz = fz - cz;
                        if (rx * dxn + rz * dzn <= 0f) continue;
                        float r = Mathf.Sqrt(rx * rx + rz * rz);
                        if (r > JetRadius) continue;
                        RaiseWindToward(c, rx / r, rz / r, Mathf.Min(u, u / (Mathf.PI * Mathf.Max(0.5f, r))));
                    }

                for (int s = 0; s < JetRadius; s++)
                {
                    int cx = down % Width + s * dxn, cz = down / Width + s * dzn;
                    if (cx <= 0 || cz <= 0 || cx >= Width - 1 || cz >= Height - 1) break;
                    int c = cz * Width + cx;
                    if (ObstacleMask[c] <= 0f) break;
                    RaiseWindToward(c, dxn, dzn, u / (1f + 0.5f * s));
                }
                RaiseWindToward(up, dxn, dzn, u);
            }
            for (int n = 0; n < jetSkyCell.Count; n++)
            {
                int code = jetSkyCell[n];
                bool outward = code >= 0;
                int h = outward ? code : -code - 1;
                float u = Mathf.Min(cap * 5f, jetSkySpeed[n]) / 5f;
                if (u <= 0.1f) continue;
                int hx = h % Width, hz = h / Width;
                int enc = enclosureOf != null ? enclosureOf[h] : 0;
                for (int dz = -JetRadius; dz <= JetRadius; dz++)
                    for (int dx = -JetRadius; dx <= JetRadius; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int cx = hx + dx, cz = hz + dz;
                        if (cx <= 0 || cz <= 0 || cx >= Width - 1 || cz >= Height - 1) continue;
                        int c = cz * Width + cx;
                        if (ObstacleMask[c] <= 0f || (enc != 0 && enclosureOf[c] != enc)) continue;
                        float r = Mathf.Sqrt(dx * dx + dz * dz);
                        if (r > JetRadius) continue;
                        float sign = outward ? 1f : -1f;
                        RaiseWindToward(c, sign * -dx / r, sign * -dz / r, u / (2f * Mathf.PI * r));
                    }
            }
        }

                private void EndChoke()
        {
            if (!chokeActive) return;
            Array.Copy(chokeBaseX, FaceOpenX, Size);
            Array.Copy(chokeBaseZ, FaceOpenZ, Size);
            chokeActive = false;
        }
    }
}
