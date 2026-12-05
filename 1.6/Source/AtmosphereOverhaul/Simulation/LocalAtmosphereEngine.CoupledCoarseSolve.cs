using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private const double CoupledCoarsePivotTolerance = 1e-12;
        private const double CoupledCoarseResidualTolerance = 1e-10;
        private const double CoupledCoarseRelaxation = 1.0;
        private const double CoupledCoarseMaxShiftPa = 20000.0;
        private const int CoupledCoarseMaxTrials = 8;

        internal enum CoupledCoarseStatus
        {
            Skipped, AlreadyConverged, Rejected, Accepted, Error
        }

        // Separate the correction outcome from diagnostic logging. No logging or
        // profiling is needed for the numerical algorithm to function.
        private struct CoupledCoarseResult
        {
            internal CoupledCoarseStatus Status;
            internal string Reason;
            internal int Groups, Trials;
            internal double ResidualBefore, ResidualAfter, Relaxation, MaxShiftPa;
            internal int DiagnosticSweep;
            internal CoupledDiagnosticGroup[] DiagnosticGroups;
        }

        // Partial-pivot Gaussian elimination (LU solve with the RHS eliminated
        // in place). The matrix and residual supplied by the caller remain intact.
        // Match v4's global relative pivot test; do not regularize the diagonal.
        private static bool TrySolveCoupledCoarseDense(double[,] matrix, double[] rhs, out double[] x)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseDenseSolve))
            {
            x = null;
            int n = rhs.Length;
            if (n == 0 || matrix.GetLength(0) != n || matrix.GetLength(1) != n) return false;
            var a = (double[,])matrix.Clone();
            var solution = (double[])rhs.Clone();
            double scale = 0d;
            for (int i = 0; i < n; i++)
            {
                if (!CoupledCoarseFinite(solution[i])) return false;
                for (int j = 0; j < n; j++)
                {
                    if (!CoupledCoarseFinite(a[i, j])) return false;
                    scale = Math.Max(scale, Math.Abs(a[i, j]));
                }
            }
            if (scale == 0d) return false;
            for (int k = 0; k < n; k++)
            {
                int best = k;
                for (int i = k + 1; i < n; i++)
                    if (Math.Abs(a[i, k]) > Math.Abs(a[best, k])) best = i;
                if (!CoupledCoarseFinite(a[best, k])
                    || Math.Abs(a[best, k]) <= scale * CoupledCoarsePivotTolerance) return false;
                if (best != k)
                {
                    for (int j = k; j < n; j++)
                    {
                        double t = a[k, j]; a[k, j] = a[best, j]; a[best, j] = t;
                    }
                    double b = solution[k]; solution[k] = solution[best]; solution[best] = b;
                }
                for (int i = k + 1; i < n; i++)
                {
                    double factor = a[i, k] / a[k, k];
                    a[i, k] = 0d;
                    for (int j = k + 1; j < n; j++)
                    {
                        a[i, j] -= factor * a[k, j];
                        if (!CoupledCoarseFinite(a[i, j])) return false;
                    }
                    solution[i] -= factor * solution[k];
                    if (!CoupledCoarseFinite(solution[i])) return false;
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = i + 1; j < n; j++) solution[i] -= a[i, j] * solution[j];
                solution[i] /= a[i, i];
                if (!CoupledCoarseFinite(solution[i])) return false;
            }
            x = solution;
            return true;
            }
        }

        private static double CoupledCoarseNorm(double[] residual)
        {
            double sum = 0d;
            foreach (double value in residual) sum += value * value;
            return Math.Sqrt(sum);
        }

        private static float[][] SnapshotCoupledCoarsePressure(CoupledCoarseSystem s)
        {
            var original = new float[s.Groups.Length][];
            for (int i = 0; i < original.Length; i++)
            {
                int[] cells = s.Groups[i].Cells;
                original[i] = new float[cells.Length];
                for (int k = 0; k < cells.Length; k++) original[i][k] = s.P[cells[k]];
            }
            return original;
        }

        private static void RestoreCoupledCoarsePressure(CoupledCoarseSystem s, float[][] original)
        {
            for (int i = 0; i < original.Length; i++)
            {
                int[] cells = s.Groups[i].Cells;
                for (int k = 0; k < cells.Length; k++) s.P[cells[k]] = original[i][k];
            }
        }

        // Each trial starts from the same saved pressure, never from an earlier
        // trial. Apply a uniform shift per group; do not clamp individual cells.
        private static bool TryApplyCoupledCoarseShift(CoupledCoarseSystem s, float[][] original,
            double[] delta, double relaxation)
        {
            for (int i = 0; i < delta.Length; i++)
            {
                int[] cells = s.Groups[i].Cells;
                double shift = relaxation * delta[i];
                for (int k = 0; k < cells.Length; k++)
                {
                    float value = (float)((double)original[i][k] + shift);
                    if (!CoupledCoarseFinite(value)) return false;
                    s.P[cells[k]] = value;
                }
            }
            return true;
        }

        // Call only at a completed sweep boundary, with no pressure workers active.
        // The base atmospheric operator and native duct linearization must remain
        // fixed for assembly, residual evaluation, and all backtracking trials.
        private CoupledCoarseResult ApplyCoupledCoarseCorrection(DuctNetwork net, float[] p, bool captureGroups)
        {
            using (LocalAtmosphereProfiler.Scope profile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseCorrection))
            {
            var result = new CoupledCoarseResult
            {
                Status = CoupledCoarseStatus.Skipped,
                ResidualBefore = double.NaN, ResidualAfter = double.NaN
            };
            CoupledCoarseSystem s = null;
            float[][] original = null;
            bool accepted = false;
            try
            {
                string skip;
                s = BuildCoupledCoarseSystem(net, p, out skip);
                if (s == null) { result.Reason = skip; return result; }
                result.Groups = s.Groups.Length;
                double[] before = EvaluateCoupledCoarseResidual(net, s);
                if (captureGroups)
                {
                    result.DiagnosticGroups = new CoupledDiagnosticGroup[s.Groups.Length];
                    for (int i = 0; i < s.Groups.Length; i++)
                        result.DiagnosticGroups[i] = new CoupledDiagnosticGroup
                        {
                            Component = s.Groups[i].Component, Cells = s.Groups[i].Cells.Length,
                            Before = before[i], After = before[i]
                        };
                }
                double norm = CoupledCoarseNorm(before);
                result.ResidualBefore = norm;
                if (!CoupledCoarseFinite(norm))
                {
                    result.Status = CoupledCoarseStatus.Rejected;
                    result.Reason = "nonfinite_projected_norm";
                    return result;
                }
                result.ResidualAfter = norm;
                if (norm <= CoupledCoarseResidualTolerance)
                {
                    result.Status = CoupledCoarseStatus.AlreadyConverged;
                    return result;
                }
                double[] delta;
                if (!TrySolveCoupledCoarseDense(s.Matrix, before, out delta))
                {
                    result.Status = CoupledCoarseStatus.Rejected;
                    result.Reason = "singular_or_nonfinite";
                    return result;
                }
                double pa = net.PaPerUnit;
                if (!CoupledCoarseFinite(pa) || pa <= 0d)
                    throw new InvalidOperationException("Invalid coarse pressure scaling.");
                double max = 0d;
                foreach (double value in delta) max = Math.Max(max, Math.Abs(value) * pa);
                if (!CoupledCoarseFinite(max))
                {
                    result.Status = CoupledCoarseStatus.Rejected;
                    result.Reason = "nonfinite_pressure_shift";
                    return result;
                }
                double relaxation = Math.Min(CoupledCoarseRelaxation,
                    max > 0d ? CoupledCoarseMaxShiftPa / max : 1d);
                using (LocalAtmosphereProfiler.Scope backtrackingProfile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseBacktracking))
                {
                    original = SnapshotCoupledCoarsePressure(s);
                    for (int trial = 0; trial < CoupledCoarseMaxTrials; trial++, relaxation *= 0.5d)
                    {
                        result.Trials = trial + 1;
                        RestoreCoupledCoarsePressure(s, original);
                        if (!TryApplyCoupledCoarseShift(s, original, delta, relaxation)) continue;
                        double[] after = EvaluateCoupledCoarseResidual(net, s);
                        double nextNorm = CoupledCoarseNorm(after);
                        if (!CoupledCoarseFinite(nextNorm) || nextNorm >= norm) continue;

                        // EvaluateFlows only writes s.Flow. Commit lagged Fs only
                        // after acceptance; rejected trials never touch transport
                        // recording or committed flow state.
                        if (net.Fs.Length != s.Flow.Length)
                            throw new InvalidOperationException("Invalid coarse flow commit dimensions.");
                        Array.Copy(s.Flow, net.Fs, net.Fs.Length);
                        ductLastWasCoarse = false;
                        accepted = true;
                        result.Status = CoupledCoarseStatus.Accepted;
                        result.ResidualAfter = nextNorm;
                        result.Relaxation = relaxation;
                        result.MaxShiftPa = max * relaxation;
                        if (result.DiagnosticGroups != null)
                            for (int i = 0; i < result.DiagnosticGroups.Length; i++)
                            {
                                result.DiagnosticGroups[i].After = after[i];
                                result.DiagnosticGroups[i].ShiftPa = delta[i] * relaxation * pa;
                            }
                        return result;
                    }
                    result.Status = CoupledCoarseStatus.Rejected;
                    result.Reason = "no_projected_residual_decrease";
                    return result;
                }
            }
            catch (InvalidOperationException ex)
            {
                // Explicit validation failures from assembly/residual evaluation
                // are reported to the caller, not routed through legacy deflation.
                result.Status = CoupledCoarseStatus.Error;
                result.Reason = ex.Message;
                return result;
            }
            finally
            {
                // Also restore after partially applied shifts or exceptions.
                // Unexpected programming errors propagate after rollback.
                if (!accepted && original != null)
                {
                    using (LocalAtmosphereProfiler.Scope rollbackProfile = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.CoupledCoarseRollback))
                        RestoreCoupledCoarsePressure(s, original);
                }
            }
            }
        }
    }
}
