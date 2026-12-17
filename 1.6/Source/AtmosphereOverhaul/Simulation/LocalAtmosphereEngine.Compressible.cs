using System;
using System.Threading.Tasks;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class LocalAtmosphereEngine
    {
        private const float AirDensity = 1.2f;
        private const float CellMetres = 1f;
        internal static int DeflationEvery = 8;
        internal static int ChokeEvery = 4;

        private float[] sorOmegaMap;
        private int sorOmegaStamp = -1;
        private float sorOmegaFixed = -1f, sorOmegaScale = -1f;

        internal static float SorOmegaFor(int extent, float meanSkyCoupling)
        {
            float rho = 0.5f * (1f + Mathf.Cos(Mathf.PI / Mathf.Max(3, extent))) * 4f / (4f + Mathf.Max(0f, meanSkyCoupling));
            return Mathf.Clamp(2f / (1f + Mathf.Sqrt(Mathf.Max(0f, 1f - rho * rho))), 1f, 1.95f);
        }

        internal static float OmegaSweepFactor = 0.4f;
        private int sorOmegaCap = -1;

        private float[] EnsureSorOmegaMap(float sky, float fixedOmega, float scale, int sweeps)
        {
            EnsureAirMoverConnectivity();
            int extentCap = OmegaSweepFactor > 0f ? Math.Max(3, Mathf.RoundToInt(OmegaSweepFactor * sweeps)) : int.MaxValue;
            if (sorOmegaMap != null && sorOmegaMap.Length == Size && sorOmegaStamp == airMoverConnectivityStamp
                && sorOmegaFixed == fixedOmega && sorOmegaScale == scale && sorOmegaCap == extentCap) return sorOmegaMap;
            sorOmegaCap = extentCap;
            if (sorOmegaMap == null || sorOmegaMap.Length != Size) sorOmegaMap = new float[Size];
            for (int i = 0; i < Size; i++)
            {
                int comp = airMoverComponents != null ? airMoverComponents[i] : 0;
                float omega = 1f;
                if (fixedOmega > 0f) omega = Mathf.Clamp(fixedOmega, 1f, 1.95f);
                else if (comp > 0 && comp < airMoverComponentCount.Count && airMoverComponentCount[comp] > 0)
                {
                    float beta = sky * airMoverComponentUnroofed[comp] / airMoverComponentCount[comp];
                    omega = 1f + scale * (SorOmegaFor(Math.Min(airMoverComponentExtent[comp], extentCap), beta) - 1f);
                }
                sorOmegaMap[i] = Mathf.Clamp(omega, 1f, 1.95f);
            }
            sorOmegaStamp = airMoverConnectivityStamp; sorOmegaFixed = fixedOmega; sorOmegaScale = scale;
            return sorOmegaMap;
        }

        internal bool ProductionAffineScheduleEligible(LocalAtmosphereSettings s)
        {
            return s!=null && s.PressureIterations==24 && !float.IsNaN(s.CompressibleSolver)
                && !float.IsInfinity(s.CompressibleSolver) && s.CompressibleSolver>=.5f
                && !float.IsNaN(s.CompressibleAdaptive) && !float.IsInfinity(s.CompressibleAdaptive)
                && s.CompressibleAdaptive<.5f && UseEnclosureDeflation && ChokeEvery==4 && DeflationEvery==8;
        }

        private float[] sorRowDelta;
        private const float ChokeSettledChange = 0.02f;
                internal int LastSolveSweeps;

                private void SolveAdaptiveSor(float[] alpha, float[] beta, float[] pn, float[] rhs, float[] omegaMap, float h, float dt,
            float toSolver, float chokeK, LocalAtmosphereSettings settings)
        {
            int min = Math.Max(1, settings.CompressibleMinSweeps), max = Math.Max(min, settings.CompressibleMaxSweeps);

            float pLevel = 0f;
            for (int i = 0; i < Size; i++) { float v = pn[i] < 0f ? -pn[i] : pn[i]; if (v > pLevel) pLevel = v; }
            float tolerance = Math.Max(Math.Max(1e-6f, settings.CompressibleSolveTolerance), 4e-7f * pLevel);
            if (sorRowDelta == null || sorRowDelta.Length != Height) sorRowDelta = new float[Height];
            float[] p = Pressure.Read;
            int nextCoarse = 1, sweeps = 0;
            float coarse = float.MaxValue;
            for (int iteration = 0; iteration < max; iteration++)
            {
                Array.Clear(sorRowDelta, 0, Height);
                CompressibleSorPass(p, alpha, beta, pn, rhs, omegaMap, sorRowDelta, 0);
                CompressibleSorPass(p, alpha, beta, pn, rhs, omegaMap, sorRowDelta, 1);
                SolveNozzlePressureEdges(p, omegaMap);
                DuctsAfterSweep(p, omegaMap);
                sweeps = iteration + 1;
                float delta = 0f;
                for (int z = 0; z < Height; z++) if (sorRowDelta[z] > delta) delta = sorRowDelta[z];
                EnsureEnclosures();
                float chokeChange = UpdateChoke(p, rhs, beta, h, dt, 1f / toSolver, chokeK);
                bool last = sweeps == max;
                bool settled = sweeps >= min && delta < tolerance && coarse < tolerance && chokeChange < ChokeSettledChange;
                if (sweeps == nextCoarse || settled || last)
                {
                    coarse = DeflateEnclosures();
                    nextCoarse = coarse < tolerance ? int.MaxValue : sweeps * 2;
                    if (coarse >= tolerance) settled = false;
                }
                if (settled) break;
            }
            LastSolveSweeps = sweeps;
        }

                internal static bool DiagnoseCompressibleSolve;
        internal float LastSolveResidual = float.NaN;

        private void MeasureSolveResidual(float[] p, float[] alpha, float[] beta, float[] pn, float[] rhs)
        {
            double r2 = 0d, b2 = 0d;
            for (int z = 1; z < Height - 1; z++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) continue;
                    float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                    float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                    if (diag <= 0f) continue;
                    double b = rhs[i] + alpha[i] * pn[i];
                    double r = b + p[i - 1] * fl + p[i + 1] * fr + p[i - Width] * fd + p[i + Width] * fu - diag * p[i];
                    r2 += r * r; b2 += b * b;
                }
            LastSolveResidual = b2 > 1e-20 ? (float)Math.Sqrt(r2 / b2) : float.NaN;
        }

                public float[] StoredPressurePa { get; private set; }
        private bool compressibleActive;
        private float[] compAlpha, compBeta, compPn, compRhs;

        public bool CompressibleActive { get { return compressibleActive; } }

                public float SolverPascalsPerUnit(LocalAtmosphereSettings settings)
        {
            if (!compressibleActive) return AtmosphereColorUtility.CurrentSolverPressureToPascals();
            return settings.PressureAccelerationScale * AirDensity * CellMetres / Mathf.Max(1e-4f, settings.TimeStep);
        }

                public float StoredPressureAt(int i)
        {
            if ((uint)i >= (uint)Size) return 0f;
            if (compressibleActive && StoredPressurePa != null) return StoredPressurePa[i];
            return SealedPressurePa != null ? SealedPressurePa[i] + PressureOddityPa[i] : 0f;
        }

        // Isolated callers also need this transition before
        // seeding a neutral field, without advancing a simulation cycle.
        internal void UpdatePressureMode(LocalAtmosphereSettings settings)
        {
            bool want = settings.CompressiblePressure > 0f;
            if (StoredPressurePa == null) StoredPressurePa = new float[Size];
            if (want == compressibleActive) return;
            if (want)
            {
                for (int i = 0; i < Size; i++)
                {
                    StoredPressurePa[i] = ObstacleMask[i] > 0f ? SealedPressurePa[i] + PressureOddityPa[i] : 0f;
                    SealedPressurePa[i] = 0f;
                    PressureOddityPa[i] = 0f;
                }
                oddityCells.Clear();
                oddityActive = false;
                sealedPressureActive = false;
            }
            else
            {
                for (int i = 0; i < Size; i++)
                {
                    PressureOddityPa[i] = ObstacleMask[i] > 0f ? StoredPressurePa[i] : 0f;
                    StoredPressurePa[i] = 0f;
                }
                RebuildOddityCells();
            }
            compressibleActive = want;
            airMoverConnectivityDirty = true;
        }

        internal float[] EnsureStoredPressure()
        {
            if (StoredPressurePa == null) StoredPressurePa = new float[Size];
            return StoredPressurePa;
        }

                internal void NotifyCompressiblePressureRestored()
        {
            if (StoredPressurePa == null) return;
            for (int i = 0; i < Size; i++)
                if (StoredPressurePa[i] != 0f) { compressibleActive = true; return; }
        }

                private void SolveCompressible(int iterations, float acceleration, LocalAtmosphereSettings settings)
        {
            float dt = Mathf.Max(1e-4f, settings.TimeStep);
            float h = Mathf.Max(1e-3f, acceleration * 0.5f);
            float toSolver = dt / Mathf.Max(1e-4f, acceleration * AirDensity * CellMetres);
            float standard = AtmosphereColorUtility.StandardPressurePascals;
            float sky = Mathf.Max(0f, settings.CompressibleSkyCoupling);
            if (compAlpha == null || compAlpha.Length != Size)
            { compAlpha = new float[Size]; compBeta = new float[Size]; compPn = new float[Size]; compRhs = new float[Size]; }
            float[] alpha = compAlpha, beta = compBeta, pn = compPn, rhs = compRhs, stored = StoredPressurePa;

            float alphaBase = CompressibleStorageCoefficient(dt, h);
            nozzleAmbientPa = AmbientSurfacePressurePa;
            nozzlePaPerUnit = 1f / toSolver;
            var affineDispatch=RequireAffineDispatch();
#if RW17
            bool interiorMic=affineDispatch?.Backend==AffineBackend.BoundedInterior;
#else
            const bool interiorMic=false;
#endif
            // The affine support reuses A's eligibility predicate with the actual pre-vent faces.
            bool jointBasis = affineDispatch!=null && affineDispatch.JointBasis;
            float[] physicalX = jointBasis ? (float[])FaceOpenX.Clone() : null;
            float[] physicalZ = jointBasis ? (float[])FaceOpenZ.Clone() : null;
            ApplyVentConductance();
            BeginChoke();
            CompressibleSetupPass(VelocityX.Read, VelocityZ.Read, alpha, beta, pn, rhs, stored, alphaBase, sky, toSolver, h);
            ApplySkyChoke(beta);
            float chokeK = (1f / toSolver) / (alphaBase * standard);

            Array.Copy(pn, Pressure.Read, Size);
            for (int x = 0; x < Width; x++) { Pressure.Read[x] = 0f; Pressure.Read[Size - Width + x] = 0f; }
            for (int z = 0; z < Height; z++) { Pressure.Read[z * Width] = 0f; Pressure.Read[z * Width + Width - 1] = 0f; }
            DuctsBeginSolve(Pressure.Read);

            // Ordinary selection keeps its existing solve-boundary mode sample.
            // The selected affine route must agree with its launch and setup.
            var currentAffine=RequireAffineDispatch();
            PreparationNeed(affineDispatch==null ? currentAffine==null : affineDispatch.Matches(currentAffine),"affine dispatch changed during setup");
            PreparationNeed(!interiorMic || (iterations==24 &&
                affineDispatch!=null && affineDispatch.IndependentPassive),"interior mic dispatch unavailable");
#if RW17
            if (affineDispatch?.MapOwner==AffineCycleAdmission.MapKind.GeneralDuct &&
                affineDispatch.GeneralCommands!=null && !affineDispatch.GeneralHasCoupling)
                SolveGeneralClosedAtmosphere(affineDispatch,()=>{
                    SolveLegacyCompressibleIterations(iterations,settings,sky,h,dt,toSolver,chokeK,alpha,beta,pn,rhs);
                    return true; });
            else
#endif
            if (affineDispatch!=null && affineDispatch.IndependentPassive)
                SolvePreparedPassiveTransaction(affineDispatch,iterations,settings,sky,h,dt,toSolver,chokeK,alpha,beta,pn,rhs,physicalX,physicalZ);
            else
                SolveLegacyCompressibleIterations(iterations, settings, sky, h, dt,
                    toSolver, chokeK, alpha, beta, pn, rhs);
            if (DiagnoseCompressibleSolve) MeasureSolveResidual(Pressure.Read, alpha, beta, pn, rhs);
            UpdateVentConductance(h);
            RecordChokedJets(Pressure.Read, beta, h, dt, 1f / toSolver, chokeK);
        }

        // Keep the upstream iteration and recording sequence separate from the future
        // experimental coupled path. Both paths will share the pressure setup and finalization.
        private void SolveLegacyCompressibleIterations(int iterations,
            LocalAtmosphereSettings settings, float sky, float h, float dt, float toSolver,
            float chokeK, float[] alpha, float[] beta, float[] pn, float[] rhs)
        {
            bool sor = settings.CompressibleSolver >= 0.5f;
            float[] omegaMap = sor ? EnsureSorOmegaMap(sky, settings.CompressibleSorOmega, Mathf.Max(0f, settings.CompressibleSorOmegaScale), iterations) : null;
            if (sor && UseEnclosureDeflation && settings.CompressibleAdaptive >= 0.5f)
                SolveAdaptiveSor(alpha, beta, pn, rhs, omegaMap, h, dt, toSolver, chokeK, settings);
            else
            {
            bool packed = sor && UseEnclosureDeflation && PackedAvailable();
            if (packed) PackedBegin(alpha, beta, pn, rhs, omegaMap);
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                if (packed)
                {

                    PackedSweep(Pressure.Read);
                    DuctsAfterSweep(Pressure.Read, omegaMap);
                    bool lastPacked = iteration == iterations - 1;
                    if (UseEnclosureDeflation && ((iteration + 1) % ChokeEvery == 0 || lastPacked))
                    {
                        EnsureEnclosures();
                        if (UpdateChoke(Pressure.Read, rhs, beta, h, dt, 1f / toSolver, chokeK) > 0f) PackedPack(alpha, beta, pn, rhs, omegaMap);
                    }
                    LastSolveSweeps = iteration + 1;
                    if ((iteration + 1) % DeflationEvery == 0 || lastPacked) DeflateEnclosures();
                    continue;
                }
                if (sor)
                {

                    float[] p = Pressure.Read;
                    if (sorRowDelta == null || sorRowDelta.Length != Height) sorRowDelta = new float[Height];
                    CompressibleSorPass(p, alpha, beta, pn, rhs, omegaMap, sorRowDelta, 0);
                    CompressibleSorPass(p, alpha, beta, pn, rhs, omegaMap, sorRowDelta, 1);
                    SolveNozzlePressureEdges(p, omegaMap);
                    DuctsAfterSweep(p, omegaMap);
                }
                else
                {
                    float[] read = Pressure.Read, write = Pressure.Write;
                    CompressibleSweepPass(read, write, alpha, beta, pn, rhs);
                    SolveNozzlePressureEdges();
                    DuctsAfterSweep(write, null);
                    Pressure.SwapReadWrite();
                }
                bool lastSweep = iteration == iterations - 1;
                if (UseEnclosureDeflation && ((iteration + 1) % ChokeEvery == 0 || lastSweep))
                { EnsureEnclosures(); UpdateChoke(Pressure.Read, rhs, beta, h, dt, 1f / toSolver, chokeK); }
                LastSolveSweeps = iteration + 1;
                if ((iteration + 1) % DeflationEvery == 0 || lastSweep)
                {
                    if (UseEnclosureDeflation) DeflateEnclosures(); else DeflateRegionMeans();
                }
            }
            }
            DuctsEndSolve(Pressure.Read);
        }

                private void DeflateRegionMeans()
        {
            EnsureAirMoverConnectivity();
            float[] p = Pressure.Read, alpha = compAlpha, beta = compBeta, pn = compPn, rhs = compRhs;
            int components = airMoverComponentStart.Count;
            if (deflationResidual == null || deflationResidual.Length < components)
            { deflationResidual = new double[components * 2]; deflationWeight = new double[components * 2]; }
            Array.Clear(deflationResidual, 0, components);
            Array.Clear(deflationWeight, 0, components);
            for (int comp = 1; comp < components; comp++)
            {
                if (airMoverOpenComponents[comp]) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];

                double r = 0d, w = 0d;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    int x = i % Width, z = i / Width;
                    if (x == 0 || z == 0 || x == Width - 1 || z == Height - 1) continue;
                    r += (double)rhs[i] + (double)alpha[i] * ((double)pn[i] - p[i]) - (double)beta[i] * p[i];
                    w += alpha[i] + beta[i];
                }
                deflationResidual[comp] = r;
                deflationWeight[comp] = w;
            }

            foreach (var pump in nozzlePumps)
            {
                if (pump.Rate == 0f) continue;
                int a = AirMoverComponentOf(pump.Inlet), b = AirMoverComponentOf(pump.Outlet);
                if (a > 0 && a < components) deflationResidual[a] -= pump.Rate;
                if (b > 0 && b < components) deflationResidual[b] += pump.Rate;
            }
            for (int comp = 1; comp < components; comp++)
            {
                if (airMoverOpenComponents[comp] || deflationWeight[comp] <= 0d) continue;
                float shift = (float)(deflationResidual[comp] / deflationWeight[comp]);
                if (shift == 0f || float.IsNaN(shift) || float.IsInfinity(shift)) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                for (int n = 0; n < count; n++) p[airMoverComponentCells[start + n]] += shift;
            }
        }
        private static float CompressibleStorageCoefficient(float dt, float h) =>
            AirDensity * CellMetres / (dt * dt * h) / AtmosphereColorUtility.StandardPressurePascals;

        private double[] deflationResidual, deflationWeight;

                private void StoreCompressiblePressure(float acceleration, LocalAtmosphereSettings settings)
        {
            float dt = Mathf.Max(1e-4f, settings.TimeStep);
            float toPascals = acceleration * AirDensity * CellMetres / dt;
            float standard = AmbientSurfacePressurePa;
            float reference = AtmosphereColorUtility.StandardPressurePascals;
            float floor = -standard;

            float ceiling = 19f * Mathf.Max(standard, reference);
            float[] p = Pressure.Read, stored = StoredPressurePa;

            float exponent = 0.4f * Mathf.Max(0f, settings.CompressibleAdiabaticFactor);
            float[] heat = thermalStep;

            if (storeBefore == null || storeBefore.Length != Size) storeBefore = new float[Size];
            float[] beforeField = storeBefore;
            Array.Copy(stored, beforeField, Size);
            for (int i = 0; i < Size; i++)
                stored[i] = ObstacleMask[i] <= 0f ? 0f : Mathf.Clamp(p[i] * toPascals, floor, ceiling);
            if (adiabaticDelta == null || adiabaticDelta.Length != Size) adiabaticDelta = new float[Size];
            Array.Clear(adiabaticDelta, 0, Size);
            if (exponent > 0f)
            Parallel.For(0, Height, z =>
            {
                int end = (z + 1) * Width;
                for (int i = z * Width; i < end; i++)
                {
                    if (ObstacleMask[i] <= 0f) continue;
                    float before = beforeField[i];
                    float after = stored[i];
                    float oldAbs = standard + before;
                    if (oldAbs < 1000f) continue;
                    float massChange = (after - before - reference * (heat != null ? heat[i] : 0f) - SourceRisePa(i, reference)) / oldAbs;
                    if (massChange > -1e-6f && massChange < 1e-6f) continue;

                    float ratio = Mathf.Clamp(1f + massChange, 0.5f, 2f);
                    float t = Temperature.Read[i];
                    float kelvin = Mathf.Max(1f, t + 273.15f);

                    float weight = Mathf.Min(1f, Mathf.Max(0f, oldAbs) / reference);
                    float delta = kelvin * (Mathf.Pow(ratio, exponent * weight) - 1f);
                    float next = ClampTemperature(t + delta, settings);
                    delta = next - t;
                    if (delta == 0f) continue;
                    Temperature.Read[i] = next;
                    adiabaticDelta[i] = delta;
                }
            });
            if (exponent > 0f) ConserveAdiabaticHeat(beforeField, heat, standard, reference);
            if (heat != null) Array.Clear(heat, 0, heat.Length);
            if (sourceVolumeAny) { Array.Clear(sourceVolumeByComponent, 0, sourceVolumeByComponent.Length); sourceVolumeAny = false; }
        }
        private float[] storeBefore, adiabaticDelta;

        private float[] sourceVolumeByComponent = new float[0];
        private bool sourceVolumeAny;

        private void NoteSourceVolume(int comp, float ledgerVolumes)
        {
            if (comp <= 0) return;
            if (sourceVolumeByComponent.Length <= comp) Array.Resize(ref sourceVolumeByComponent, Math.Max(comp + 1, sourceVolumeByComponent.Length * 2));
            sourceVolumeByComponent[comp] += ledgerVolumes;
            sourceVolumeAny = true;
        }

                private float SourceRisePa(int i, float reference)
        {
            if (!sourceVolumeAny || airMoverComponents == null) return 0f;
            int comp = airMoverComponents[i];
            if (comp <= 0 || comp >= sourceVolumeByComponent.Length || comp >= airMoverOpenComponents.Count) return 0f;
            if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp]) return 0f;
            float v = sourceVolumeByComponent[comp];
            if (v == 0f) return 0f;
            int cells = airMoverComponentCount[comp];
            return cells > 0 ? reference * v / cells : 0f;
        }

                private void ConserveAdiabaticHeat(float[] before, float[] heat, float ambient, float reference)
        {
            EnsureAirMoverConnectivity();
            float[] after = StoredPressurePa, t = Temperature.Read, d = adiabaticDelta;
            int components = airMoverComponentStart.Count;
            for (int comp = 1; comp < components; comp++)
            {
                if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp]) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                double massBefore = 0d, massAfter = 0d, energy = 0d, weight = 0d;
                bool any = false;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    if (ObstacleMask[i] <= 0f) continue;
                    massBefore += ambient + before[i];
                    massAfter += ambient + after[i] - reference * (heat != null ? heat[i] : 0f) - SourceRisePa(i, reference);
                    double w = Math.Max(0d, ambient + after[i]) / Math.Max(1d, t[i] + 273.15d);
                    energy += w * d[i];
                    weight += w;
                    if (d[i] != 0f) any = true;
                }
                if (!any || weight <= 0d) continue;
                if (Math.Abs(massAfter - massBefore) > 1e-5d * Math.Max(1d, Math.Abs(massBefore))) continue;
                float shift = (float)(-energy / weight);
                if (shift == 0f || float.IsNaN(shift)) continue;
                for (int n = 0; n < count; n++)
                {
                    int i = airMoverComponentCells[start + n];
                    if (ObstacleMask[i] > 0f) t[i] += shift;
                }
            }
        }

                private void CancelWallNormalOneSidedGradient(float acceleration)
        {
            float[] p = Pressure.Read, vx = VelocityX.Read, vz = VelocityZ.Read;
            for (int z = 1; z < Height - 1; z++)
            {
                int row = z * Width;
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = row + x;
                    float mask = ObstacleMask[i];
                    if (mask <= 0f) continue;

                    float right = FaceOpenX[i], left = FaceOpenX[i - 1];
                    if ((right > 0f) != (left > 0f))
                    {
                        int n = right > 0f ? i + 1 : i - 1, n2 = right > 0f ? i + 2 : i - 2;
                        bool far = (uint)n2 < (uint)Size && n2 / Width == z && (right > 0f ? FaceOpenX[n] : FaceOpenX[n2]) > 0f;
                        if (far)
                        {
                            float zig = Zigzag(p[i], p[n], p[n2]);
                            if (zig != 0f) vx[i] += acceleration * (right > 0f ? zig : -zig) * mask;
                        }
                    }
                    float up = FaceOpenZ[i], down = FaceOpenZ[i - Width];
                    if ((up > 0f) != (down > 0f))
                    {
                        int n = up > 0f ? i + Width : i - Width, n2 = up > 0f ? i + 2 * Width : i - 2 * Width;
                        bool far = (uint)n2 < (uint)Size && (up > 0f ? FaceOpenZ[n] : FaceOpenZ[n2]) > 0f;
                        if (far)
                        {
                            float zig = Zigzag(p[i], p[n], p[n2]);
                            if (zig != 0f) vz[i] += acceleration * (up > 0f ? zig : -zig) * mask;
                        }
                    }
                }
            }
        }

                private static float Zigzag(float p0, float p1, float p2)
        {
            float a = p1 - p0, b = p2 - p1;
            if (a * b >= 0f) return 0f;
            float m = Mathf.Min(Mathf.Abs(a), Mathf.Abs(b));
            return a > 0f ? m : -m;
        }

                private void DropMovedOxygenResidual()
        {
            if (oxygenResidual == null) return;
            byte[] before = Oxygen.Write, after = Oxygen.Read;
            float[] residual = oxygenResidual;
            Parallel.For(0, Height, z =>
            {
                int end = (z + 1) * Width;
                for (int i = z * Width; i < end; i++)
                    if (residual[i] != 0f && (before[i] != after[i] || ObstacleMask[i] <= 0f))
                        residual[i] = 0f;
            });
        }

        private float[] thermalExpansion, thermalStep;
        private bool thermalExpansionAny;

        private float[] componentMeanKelvin;
        private bool componentMeanDirty = true;

        private void RefreshComponentMeanKelvin()
        {
            componentMeanDirty = false;
            EnsureAirMoverConnectivity();
            int components = airMoverComponentStart.Count;
            if (componentMeanKelvin == null || componentMeanKelvin.Length < components)
                componentMeanKelvin = new float[Math.Max(16, components * 2)];
            float[] t = Temperature.Read;
            for (int comp = 1; comp < components; comp++)
            {
                componentMeanKelvin[comp] = 0f;
                if (airMoverOpenComponents[comp] || airMoverSkyComponents[comp]) continue;
                int start = airMoverComponentStart[comp], count = airMoverComponentCount[comp];
                double sum = 0d; int n = 0;
                for (int k = 0; k < count; k++)
                {
                    int i = airMoverComponentCells[start + k];
                    if (ObstacleMask[i] <= 0f) continue;
                    sum += t[i] + 273.15d; n++;
                }
                if (n > 0) componentMeanKelvin[comp] = (float)(sum / n);
            }
        }

        private void NoteThermalExpansion(int index, float deltaCelsius)
        {
            if (thermalExpansion == null || thermalExpansion.Length != Size) thermalExpansion = new float[Size];
            if (componentMeanDirty) RefreshComponentMeanKelvin();
            float kelvin = Mathf.Max(50f, Temperature.Read[index] + 273.15f);
            int comp = airMoverComponents != null && (uint)index < (uint)airMoverComponents.Length ? airMoverComponents[index] : 0;
            if (comp > 0 && comp < componentMeanKelvin.Length && componentMeanKelvin[comp] > 0f)
                kelvin = Mathf.Max(50f, componentMeanKelvin[comp]);

            float absolute = Mathf.Max(0f, AmbientSurfacePressurePa + (StoredPressurePa != null ? StoredPressurePa[index] : 0f));
            thermalExpansion[index] += deltaCelsius / kelvin * (absolute / AtmosphereColorUtility.StandardPressurePascals);
            thermalExpansionAny = true;
        }

                private void NoteVaporVolume(int index, float deltaHpa)
        {
            if (thermalExpansion == null || thermalExpansion.Length != Size) thermalExpansion = new float[Size];
            thermalExpansion[index] += deltaHpa * 100f / AtmosphereColorUtility.StandardPressurePascals;
            thermalExpansionAny = true;
        }

        private float[] phaseTemperature, phaseVapor;

        private void BeginPhaseChangeCapture()
        {
            if (!compressibleActive) return;
            if (phaseTemperature == null || phaseTemperature.Length != Size) { phaseTemperature = new float[Size]; phaseVapor = new float[Size]; }
            Array.Copy(Temperature.Read, phaseTemperature, Size);
            Array.Copy(Moisture.Read, phaseVapor, Size);
        }

        private void EndPhaseChangeCapture()
        {
            if (!compressibleActive || phaseTemperature == null) return;
            float[] t = Temperature.Read, v = Moisture.Read;
            for (int i = 0; i < Size; i++)
            {
                if (RoofMask[i] <= 0.5f || ObstacleMask[i] <= 0f) continue;
                float dt = t[i] - phaseTemperature[i], dv = v[i] - phaseVapor[i];
                if (dt != 0f) NoteThermalExpansion(i, dt);
                if (dv != 0f) NoteVaporVolume(i, dv);
            }
        }

        private void AddThermalExpansionSources(LocalAtmosphereSettings settings)
        {
            componentMeanDirty = true;
            if (!thermalExpansionAny || thermalExpansion == null) return;
            if (thermalStep == null || thermalStep.Length != Size) thermalStep = new float[Size];
            float denominator = settings.TimeStep * settings.PressureAccelerationScale;
            if (denominator > 0f)
                for (int i = 0; i < Size; i++)
                {
                    float v = thermalExpansion[i];
                    if (v == 0f) continue;
                    if (ObstacleMask[i] > 0f) externalDivergence[i] += v / denominator / ObstacleMask[i];
                    thermalStep[i] = v;
                    thermalExpansion[i] = 0f;
                }
            else Array.Clear(thermalExpansion, 0, Size);
            thermalExpansionAny = false;
        }

        private float nozzleAmbientPa, nozzlePaPerUnit;

                internal void AddStoredPressurePa(int i, float pascals)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f || pascals == 0f) return;
            float[] stored = EnsureStoredPressure();
            float ambient = AmbientSurfacePressurePa;
            stored[i] = Mathf.Clamp(stored[i] + pascals, -ambient, 19f * Mathf.Max(ambient, AtmosphereColorUtility.StandardPressurePascals));
        }

                internal void SeedCellOxygen(int i, int oxygenPercent)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f) return;
            byte o = (byte)Mathf.Clamp(oxygenPercent, 0, 100);
            Oxygen.Read[i] = o; Oxygen.Write[i] = o; Oxygen.Snapshot[i] = o;
            if (oxygenResidual != null) oxygenResidual[i] = 0f;
        }

                internal void SeedCellTemperature(int i, float celsius)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f) return;
            float t = ClampTemperature(celsius);
            Temperature.Read[i] = t; Temperature.Write[i] = t; Temperature.Snapshot[i] = t;
            if (GroundTemperature != null)
            {
                float g = t;
                if (GroundMinTemp != null) g = Mathf.Max(g, GroundMinTemp[i]);
                if (GroundMaxTemp != null) g = Mathf.Min(g, GroundMaxTemp[i]);
                GroundTemperature[i] = g;
            }
        }

                internal void SeedCellAir(int i, float absolutePa, float celsius, float vapor, int oxygenPercent)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f) return;
            float[] stored = EnsureStoredPressure();
            float ambient = AmbientSurfacePressurePa;
            stored[i] = Mathf.Clamp(absolutePa - ambient, -ambient, 19f * Mathf.Max(ambient, AtmosphereColorUtility.StandardPressurePascals));
            float t = ClampTemperature(celsius);
            Temperature.Read[i] = t; Temperature.Write[i] = t; Temperature.Snapshot[i] = t;
            float v = Mathf.Max(0f, vapor);
            Moisture.Read[i] = v; Moisture.Write[i] = v; Moisture.Snapshot[i] = v;
            byte o = (byte)Mathf.Clamp(oxygenPercent, 0, 100);
            Oxygen.Read[i] = o; Oxygen.Write[i] = o; Oxygen.Snapshot[i] = o;
            if (oxygenResidual != null) oxygenResidual[i] = 0f;

            VelocityX.Read[i] = 0f; VelocityX.Write[i] = 0f; VelocityX.Snapshot[i] = 0f;
            VelocityZ.Read[i] = 0f; VelocityZ.Write[i] = 0f; VelocityZ.Snapshot[i] = 0f;
        }

                internal float MaxStoredPressurePa()
        {
            float[] stored = StoredPressurePa;
            if (stored == null || !compressibleActive) return 0f;
            float max = 0f;
            for (int i = 0; i < stored.Length; i++) if (stored[i] > max) max = stored[i];
            return max;
        }

                public void ResetStoredPressure()
        {
            if (StoredPressurePa != null) Array.Clear(StoredPressurePa, 0, StoredPressurePa.Length);
        }
    }
}
