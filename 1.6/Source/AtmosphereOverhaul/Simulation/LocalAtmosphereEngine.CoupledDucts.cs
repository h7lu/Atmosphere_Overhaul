using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
    internal enum ExperimentalDuctSolverMode
    {
        Legacy = 0, RhsOnly = 1, CoupledCoarse = 2
    }

    public sealed partial class LocalAtmosphereEngine
    {
        // Process-local development switch, deliberately independent of profiling and
        // the existing solver flags. Not persisted; legacy is the default on startup.
        internal static volatile ExperimentalDuctSolverMode ExperimentalDuctMode;
        private const double CoupledDuctRhsRelaxation = 0.2;
        private const int CoupledCoarseEvery = 8;

        // Allocate only for the opt-in path. Rebuild the port mapping at each solve;
        // do not cache topology across solves until invalidation rules are established.
        private float[] coupledDuctRhs;
        private Dictionary<int, int> coupledDuctPortSlots;
        private int[] coupledDuctCells, coupledDuctGrilleSlots;
        private double[] coupledDuctSums;
        private int coupledDuctCellCount;

        private bool HasActiveDuctCoupling()
        {
            DuctNetwork net = Ducts;
            if (net == null || !net.Prepared) return false;
            for (int g = 0; g < net.Grilles.Length; g++)
                if (net.GrilleComponent[g] >= 0 && net.GrilleIsOpen(g)) return true;
            return false;
        }

        private void PrepareCoupledDuctRhs(DuctNetwork net, float[] rhs)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledDuctRhsPrepare))
            {
            int n = net.Grilles.Length;
            if (net.Fs.Length != n || rhs.Length != Size)
                throw new InvalidOperationException("Unexpected coupled duct RHS dimensions.");
            if (coupledDuctRhs == null || coupledDuctRhs.Length != Size)
                coupledDuctRhs = new float[Size];
            // Base RHS stays unmodified, including during exceptions, nozzle solves,
            // residual measurement and coarse correction. Only port entries change.
            Array.Copy(rhs, coupledDuctRhs, Size);
            if (coupledDuctPortSlots == null) coupledDuctPortSlots = new Dictionary<int, int>(n);
            else coupledDuctPortSlots.Clear();
            if (coupledDuctCells == null || coupledDuctCells.Length < n)
            {
                coupledDuctCells = new int[n];
                coupledDuctGrilleSlots = new int[n];
                coupledDuctSums = new double[n];
            }
            coupledDuctCellCount = 0;
            for (int g = 0; g < n; g++)
            {
                int c = net.Grilles[g].Port;
                if ((uint)c >= (uint)Size)
                    throw new InvalidOperationException("Invalid coupled duct port index.");
                int slot;
                if (!coupledDuctPortSlots.TryGetValue(c, out slot))
                {
                    slot = coupledDuctCellCount++;
                    coupledDuctPortSlots.Add(c, slot);
                    coupledDuctCells[slot] = c;
                }
                coupledDuctGrilleSlots[g] = slot;
            }
            }
        }

        private void RefreshCoupledDuctRhs(DuctNetwork net, float[] rhs)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledDuctRhsRefresh))
            {
            Array.Clear(coupledDuctSums, 0, coupledDuctCellCount);
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                double f = net.Fs[g];
                if (double.IsNaN(f) || double.IsInfinity(f))
                    throw new InvalidOperationException("Nonfinite lagged duct flow.");
                coupledDuctSums[coupledDuctGrilleSlots[g]] += f;
            }
            for (int slot = 0; slot < coupledDuctCellCount; slot++)
            {
                int c = coupledDuctCells[slot];
                // Fs already uses the native pressure equation's units. Positive
                // flow leaves the atmospheric cell. Sum before casting to float.
                float value = (float)(rhs[c] - coupledDuctSums[slot]);
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new InvalidOperationException("Nonfinite effective duct RHS.");
                coupledDuctRhs[c] = value;
            }
            }
        }

        private void RefreshCoupledDuctFlows(DuctNetwork net, float[] p, double relaxation)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledDuctFlowRefresh))
            {
            EnsureDuctScratch(net.Grilles.Length);
            net.EvaluateFlows(p, ductEval, null);
            int n = net.Grilles.Length;
            for (int g = 0; g < n; g++)
            {
                double exact = ductEval[g], previous = net.Fs[g];
                if (double.IsNaN(exact) || double.IsInfinity(exact)
                    || double.IsNaN(previous) || double.IsInfinity(previous))
                    throw new InvalidOperationException("Nonfinite coupled duct flow.");
                // For the final evaluation, copy the exact value rather than
                // performing an algebraically equivalent but rounded interpolation.
                double next = relaxation == 1.0 ? exact : previous + relaxation * (exact - previous);
                if (double.IsNaN(next) || double.IsInfinity(next))
                    throw new InvalidOperationException("Nonfinite relaxed duct flow.");
                ductEval[g] = next;
            }
            Array.Copy(ductEval, net.Fs, n);
            ductLastWasCoarse = false;
            }
        }

        private LocalAtmosphereSolverPath SolveCoupledCompressibleIterations(int iterations,
            LocalAtmosphereSettings settings, float sky, float[] alpha, float[] beta, float[] pn, float[] rhs,
            ExperimentalDuctSolverMode mode, int profileGeneration)
        {
            DuctNetwork net = Ducts;
            var diagnosticSession = System.Threading.Volatile.Read(ref coupledDiagnosticSession);
            var diagnosticRun = diagnosticSession != null && diagnosticSession.Enabled ? diagnosticSession.Begin() : null;
            try
            {
                return RunCoupledCompressibleIterations(iterations, settings, sky, alpha, beta, pn, rhs,
                    mode, profileGeneration, net, diagnosticSession, diagnosticRun);
            }
            catch
            {
                if (diagnosticRun != null) diagnosticSession.Fail();
                throw;
            }
        }

        private LocalAtmosphereSolverPath RunCoupledCompressibleIterations(int iterations,
            LocalAtmosphereSettings settings, float sky, float[] alpha, float[] beta, float[] pn, float[] rhs,
            ExperimentalDuctSolverMode mode, int profileGeneration, DuctNetwork net,
            CoupledDiagnosticSession diagnosticSession, CoupledDiagnosticRun diagnosticRun)
        {
            bool sor = settings.CompressibleSolver >= 0.5f;
            float[] omegaMap = sor ? EnsureSorOmegaMap(sky, settings.CompressibleSorOmega,
                Mathf.Max(0f, settings.CompressibleSorOmegaScale), iterations) : null;
            PrepareCoupledDuctRhs(net, rhs);
            LastSolveSweeps = 0;
            if (sor && (sorRowDelta == null || sorRowDelta.Length != Height))
                sorRowDelta = new float[Height];

            // Experimental fixed-sweep paths. Match the v4 local sweep schedule:
            // fixed unpacked sweeps, legacy nozzle edges, no iterative choke update
            // or legacy deflation. Initial setup/choke and finalization stay shared.
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                RefreshCoupledDuctRhs(net, rhs);
                if (sor)
                {
                    float[] p = Pressure.Read;
                    CompressibleSorPass(p, alpha, beta, pn, coupledDuctRhs, omegaMap, sorRowDelta, 0);
                    CompressibleSorPass(p, alpha, beta, pn, coupledDuctRhs, omegaMap, sorRowDelta, 1);
                    SolveNozzlePressureEdges(p, omegaMap);
                    RefreshCoupledDuctFlows(net, p, CoupledDuctRhsRelaxation);
                }
                else
                {
                    float[] read = Pressure.Read, write = Pressure.Write;
                    CompressibleSweepPass(read, write, alpha, beta, pn, coupledDuctRhs);
                    SolveNozzlePressureEdges(write, null);
                    RefreshCoupledDuctFlows(net, write, CoupledDuctRhsRelaxation);
                    Pressure.SwapReadWrite();
                }
                LastSolveSweeps = iteration + 1;
                // Coarse evaluation sees the base RHS and the completed pressure
                // field, not the lagged effective RHS or Jacobi's previous buffer.
                // A successful correction refreshes Fs for the next sweep.
                if (mode == ExperimentalDuctSolverMode.CoupledCoarse
                    && (LastSolveSweeps % CoupledCoarseEvery == 0 || LastSolveSweeps == iterations))
                {
                    CoupledCoarseResult outcome = ApplyCoupledCoarseCorrection(net, Pressure.Read,
                        diagnosticRun != null && diagnosticRun.Sampled);
                    if (diagnosticRun != null)
                    {
                        outcome.DiagnosticSweep = LastSolveSweeps;
                        diagnosticRun.Corrections.Add(outcome);
                    }
                    LocalAtmosphereProfiler.RecordCoupledCoarseOutcome(profileGeneration, outcome.Status);
                }
            }

            // Do not ship intermediate relaxed flows to transport. This matches
            // v4 final recording, not the v3 RHS-only control's relaxed recording.
            double[] preFinalLagged = diagnosticRun != null && diagnosticRun.Sampled ? (double[])net.Fs.Clone() : null;
            using (LocalAtmosphereProfiler.Scope finalFlowProfile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledDuctFinalFlow))
            {
                float[] finalPressure = Pressure.Read;
                for (int g = 0; g < net.Grilles.Length; g++)
                {
                    float p = finalPressure[net.Grilles[g].Port];
                    if (float.IsNaN(p) || float.IsInfinity(p))
                        throw new InvalidOperationException("Nonfinite final duct port pressure.");
                }
                RefreshCoupledDuctFlows(net, finalPressure, 1.0);
                DuctsEndSolve(finalPressure);
            }
            if (diagnosticRun != null)
            {
                if (diagnosticRun.Sampled)
                    TryCaptureCoupledDiagnosticSample(diagnosticRun, net, Pressure.Read, preFinalLagged, sor, mode);
                diagnosticSession.Complete(diagnosticRun);
            }
            if (mode == ExperimentalDuctSolverMode.CoupledCoarse)
                return sor ? LocalAtmosphereSolverPath.CoupledCoarseSor : LocalAtmosphereSolverPath.CoupledCoarseJacobi;
            return sor ? LocalAtmosphereSolverPath.CoupledRhsSor : LocalAtmosphereSolverPath.CoupledRhsJacobi;
        }
    }
}
