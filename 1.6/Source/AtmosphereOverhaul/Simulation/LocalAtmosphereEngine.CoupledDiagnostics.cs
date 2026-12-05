using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Per engine, process-local, independent of profiling. A session change
        // takes effect at a solve boundary. Export only sees completed solves.
        private const int CoupledDiagnosticEvery = 10;
        private const int CoupledDiagnosticCapacity = 64;
        private const int CoupledDiagnosticPortLimit = 32;
        private CoupledDiagnosticSession coupledDiagnosticSession;

        internal void StartCoupledDiagnostics(int tick)
        {
            Volatile.Write(ref coupledDiagnosticSession, new CoupledDiagnosticSession(tick));
        }

        internal void StopCoupledDiagnostics()
        {
            var session = Volatile.Read(ref coupledDiagnosticSession);
            if (session != null) session.Enabled = false;
        }

        internal string ExportCoupledDiagnostics(int mapId, int tick)
        {
            var session = Volatile.Read(ref coupledDiagnosticSession);
            return session == null ? null : session.Export(mapId, tick, Width, Height);
        }

        private struct CoupledDiagnosticGroup
        {
            internal int Component, Cells;
            internal double Before, After, ShiftPa;
        }

        private sealed class CoupledDiagnosticRun
        {
            internal readonly long Ordinal;
            internal readonly bool Sampled;
            internal readonly List<CoupledCoarseResult> Corrections = new List<CoupledCoarseResult>();
            internal string SampleJson;
            internal bool FinalValid, Recorded;
            internal double RecordedGap = double.NaN, LaggedGap = double.NaN, PortPressureGap = double.NaN;
            internal CoupledDiagnosticRun(long ordinal)
            {
                Ordinal = ordinal;
                Sampled = ordinal == 1 || ordinal % CoupledDiagnosticEvery == 0;
            }
        }

        private sealed class CoupledDiagnosticSession
        {
            internal volatile bool Enabled = true;
            private readonly int startTick;
            private readonly object gate = new object();
            private readonly Queue<string> samples = new Queue<string>(CoupledDiagnosticCapacity);
            private readonly long[] outcomes = new long[5];
            private readonly Dictionary<string, long> reasons = new Dictionary<string, long>();
            private long completed, failed, sampled, invalidSamples, recordedSamples;
            private double maxBefore = double.NaN, maxAcceptedAfter = double.NaN;
            private double maxShift = double.NaN, minRelaxation = double.NaN;
            private double maxRecordedGap = double.NaN, maxLaggedGap = double.NaN, maxPortPressureGap = double.NaN;

            internal CoupledDiagnosticSession(int tick) { startTick = tick; }
            // Each engine executes solves serially. An aborted attempt must not
            // consume the next completed-solve ordinal or its sampling slot.
            internal CoupledDiagnosticRun Begin()
            {
                lock (gate) return new CoupledDiagnosticRun(completed + 1);
            }

            internal void Fail()
            {
                lock (gate) failed++;
            }

            internal void Complete(CoupledDiagnosticRun run)
            {
                lock (gate)
                {
                    completed++;
                    foreach (var c in run.Corrections)
                    {
                        outcomes[(int)c.Status]++;
                        if (!string.IsNullOrEmpty(c.Reason))
                        {
                            string reason = c.Reason;
                            if (reasons.Count >= 64 && !reasons.ContainsKey(reason)) reason = "other";
                            long count;
                            reasons.TryGetValue(reason, out count);
                            reasons[reason] = count + 1;
                        }
                        DiagnosticMax(ref maxBefore, c.ResidualBefore);
                        if (c.Status == CoupledCoarseStatus.Accepted)
                        {
                            DiagnosticMax(ref maxAcceptedAfter, c.ResidualAfter);
                            DiagnosticMax(ref maxShift, c.MaxShiftPa);
                            if (CoupledCoarseFinite(c.Relaxation))
                                minRelaxation = double.IsNaN(minRelaxation) ? c.Relaxation : Math.Min(minRelaxation, c.Relaxation);
                        }
                    }
                    if (!run.Sampled) return;
                    sampled++;
                    if (!run.FinalValid) invalidSamples++;
                    if (run.Recorded) recordedSamples++;
                    DiagnosticMax(ref maxRecordedGap, run.RecordedGap);
                    DiagnosticMax(ref maxLaggedGap, run.LaggedGap);
                    DiagnosticMax(ref maxPortPressureGap, run.PortPressureGap);
                    if (samples.Count == CoupledDiagnosticCapacity) samples.Dequeue();
                    samples.Enqueue(run.SampleJson);
                }
            }

            internal string Export(int mapId, int tick, int width, int height)
            {
                lock (gate)
                {
                    var b = new StringBuilder(8192);
                    b.Append("{\"schema\":\"ao.coupled-diagnostics.v1\",\"mapId\":").Append(mapId)
                        .Append(",\"width\":").Append(width).Append(",\"height\":").Append(height)
                        .Append(",\"startGameTick\":").Append(startTick).Append(",\"exportGameTick\":").Append(tick)
                        .Append(",\"enabled\":").Append(Enabled ? "true" : "false")
                        .Append(",\"sampleEvery\":").Append(CoupledDiagnosticEvery)
                        .Append(",\"sampleCapacity\":").Append(CoupledDiagnosticCapacity)
                        .Append(",\"portDetailLimit\":").Append(CoupledDiagnosticPortLimit)
                        .Append(",\"residualScope\":\"base atmospheric equation plus exact duct terms; nozzle terms excluded; pre-storage pressure field\"")
                        .Append(",\"summary\":{\"completedCoupledSolves\":").Append(completed)
                        .Append(",\"failedCoupledSolves\":").Append(failed)
                        .Append(",\"sampledSolves\":").Append(sampled).Append(",\"invalidSamples\":").Append(invalidSamples)
                        .Append(",\"recordedSamples\":").Append(recordedSamples)
                        .Append(",\"retainedSamples\":").Append(samples.Count).Append(",\"coarseOutcomes\":{");
                    for (int i = 0; i < outcomes.Length; i++)
                    {
                        if (i != 0) b.Append(',');
                        DiagnosticString(b, ((CoupledCoarseStatus)i).ToString()); b.Append(':').Append(outcomes[i]);
                    }
                    b.Append("},\"reasons\":{");
                    bool first = true;
                    foreach (var r in reasons)
                    {
                        if (!first) b.Append(','); first = false;
                        DiagnosticString(b, r.Key); b.Append(':').Append(r.Value);
                    }
                    b.Append('}');
                    DiagnosticNumber(b, "maxProjectedResidualBefore", maxBefore);
                    DiagnosticNumber(b, "maxAcceptedProjectedResidualAfter", maxAcceptedAfter);
                    DiagnosticNumber(b, "maxAcceptedShiftPa", maxShift);
                    DiagnosticNumber(b, "minAcceptedRelaxation", minRelaxation);
                    DiagnosticNumber(b, "maxSampledRecordedFlowGapSolverUnits", maxRecordedGap);
                    DiagnosticNumber(b, "maxSampledPreFinalLaggedFlowGapSolverUnits", maxLaggedGap);
                    DiagnosticNumber(b, "maxSampledRecordedPortPressureGapPa", maxPortPressureGap);
                    b.Append("},\"samples\":[");
                    first = true;
                    foreach (string sample in samples)
                    {
                        if (!first) b.Append(','); first = false;
                        b.Append(sample);
                    }
                    return b.Append("]}").ToString();
                }
            }
        }

        private static void DiagnosticMax(ref double target, double value)
        {
            if (CoupledCoarseFinite(value)) target = double.IsNaN(target) ? value : Math.Max(target, value);
        }

        private static void DiagnosticValue(StringBuilder b, double value)
        {
            b.Append(CoupledCoarseFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "null");
        }

        private static void DiagnosticNumber(StringBuilder b, string name, double value)
        {
            b.Append(','); DiagnosticString(b, name); b.Append(':'); DiagnosticValue(b, value);
        }

        private static void DiagnosticString(StringBuilder b, string value)
        {
            if (value == null) { b.Append("null"); return; }
            b.Append('"');
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(c);
            }
            b.Append('"');
        }

        private static void AppendDiagnosticCoarse(StringBuilder b, CoupledCoarseResult r)
        {
            b.Append("{\"sweep\":").Append(r.DiagnosticSweep).Append(",\"status\":");
            DiagnosticString(b, r.Status.ToString()); b.Append(",\"reason\":"); DiagnosticString(b, r.Reason);
            b.Append(",\"groups\":").Append(r.Groups).Append(",\"trials\":").Append(r.Trials);
            DiagnosticNumber(b, "projectedResidualBefore", r.ResidualBefore);
            DiagnosticNumber(b, "projectedResidualAfter", r.ResidualAfter);
            DiagnosticNumber(b, "relaxation", r.Relaxation);
            DiagnosticNumber(b, "maxShiftPa", r.MaxShiftPa);
            b.Append(",\"groupDetails\":[");
            if (r.DiagnosticGroups != null)
                for (int i = 0; i < r.DiagnosticGroups.Length; i++)
                {
                    if (i != 0) b.Append(',');
                    var g = r.DiagnosticGroups[i];
                    b.Append("{\"component\":").Append(g.Component).Append(",\"cells\":").Append(g.Cells);
                    DiagnosticNumber(b, "signedResidualBefore", g.Before);
                    DiagnosticNumber(b, "signedResidualAfter", g.After);
                    DiagnosticNumber(b, "nominalShiftPa", g.ShiftPa);
                    b.Append('}');
                }
            b.Append("]}");
        }

        private struct CoupledDiagnosticResidual
        {
            internal int Cells, Invalid;
            internal double Sum, SumSq, B2, PressureSum;
            internal double MinPa, MaxPa, MaxAbs;
            internal void Add(double r, double rhs, double pressurePa)
            {
                if (!CoupledCoarseFinite(r) || !CoupledCoarseFinite(rhs) || !CoupledCoarseFinite(pressurePa))
                { Invalid++; return; }
                if (Cells == 0) { MinPa = pressurePa; MaxPa = pressurePa; }
                else { MinPa = Math.Min(MinPa, pressurePa); MaxPa = Math.Max(MaxPa, pressurePa); }
                Cells++; Sum += r; SumSq += r * r; B2 += rhs * rhs; PressureSum += pressurePa;
                MaxAbs = Math.Max(MaxAbs, Math.Abs(r));
            }
            internal void AppendJson(StringBuilder b)
            {
                b.Append("\"cells\":").Append(Cells).Append(",\"nonfiniteCells\":").Append(Invalid);
                DiagnosticNumber(b, "signedSum", Cells > 0 ? Sum : double.NaN);
                DiagnosticNumber(b, "rms", Cells > 0 ? Math.Sqrt(SumSq / Cells) : double.NaN);
                DiagnosticNumber(b, "relativeL2", B2 > 1e-20 ? Math.Sqrt(SumSq / B2) : double.NaN);
                DiagnosticNumber(b, "maxAbsResidual", Cells > 0 ? MaxAbs : double.NaN);
                DiagnosticNumber(b, "minAbsolutePressurePa", Cells > 0 ? MinPa : double.NaN);
                DiagnosticNumber(b, "maxAbsolutePressurePa", Cells > 0 ? MaxPa : double.NaN);
                DiagnosticNumber(b, "meanAbsolutePressurePa", Cells > 0 ? Math.Max(MinPa, Math.Min(MaxPa, PressureSum / Cells)) : double.NaN);
            }
        }

        private void TryCaptureCoupledDiagnosticSample(CoupledDiagnosticRun run, DuctNetwork net,
            float[] p, double[] preFinalLagged, bool sor, ExperimentalDuctSolverMode mode)
        {
            try { CaptureCoupledDiagnosticSample(run, net, p, preFinalLagged, sor, mode); }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                run.FinalValid = false;
                run.Recorded = false;
                run.RecordedGap = run.LaggedGap = run.PortPressureGap = double.NaN;
                var b = new StringBuilder();
                b.Append("{\"solve\":").Append(run.Ordinal).Append(",\"validFinalSample\":false,\"diagnosticError\":");
                DiagnosticString(b, ex.GetType().Name + ": " + ex.Message);
                run.SampleJson = b.Append('}').ToString();
            }
        }

        // Observe final pressure and actual FRecorded, not a second copy of Fs.
        // Called after recording, before any pressure-storage/transport update.
        // All arrays written by this method are diagnostic-only scratch.
        private void CaptureCoupledDiagnosticSample(CoupledDiagnosticRun run, DuctNetwork net,
            float[] p, double[] preFinalLagged, bool sor, ExperimentalDuctSolverMode mode)
        {
            var b = new StringBuilder(4096);
            b.Append("{\"solve\":").Append(run.Ordinal).Append(",\"sweeps\":").Append(LastSolveSweeps)
                .Append(",\"mode\":"); DiagnosticString(b, mode.ToString());
            b.Append(",\"localSolver\":"); DiagnosticString(b, sor ? "SOR" : "Jacobi");
            b.Append(",\"nozzlePumps\":").Append(nozzlePumps.Count)
                .Append(",\"ductNodes\":").Append(net.NodeCount)
                .Append(",\"ductComponents\":").Append(net.ComponentCount)
                .Append(",\"fanCount\":").Append(net.FanSpeed.Length).Append(",\"fanSpeeds\":[");
            for (int i = 0; i < Math.Min(net.FanSpeed.Length, CoupledDiagnosticPortLimit); i++)
            { if (i != 0) b.Append(','); DiagnosticValue(b, net.FanSpeed[i]); }
            b.Append(']');
            DiagnosticNumber(b, "ambientPa", AmbientSurfacePressurePa);
            DiagnosticNumber(b, "paPerUnit", net.PaPerUnit);
            DiagnosticNumber(b, "fPerQ", net.FPerQ);
            b.Append(",\"corrections\":[");
            for (int i = 0; i < run.Corrections.Count; i++)
            { if (i != 0) b.Append(','); AppendDiagnosticCoarse(b, run.Corrections[i]); }
            b.Append(']');
            int n = net.Grilles.Length;
            var exact = new double[n];
            net.EvaluateFlows(p, exact, null);
            var flowByCell = new Dictionary<int, double>();
            double recordedGap = 0d, laggedGap = 0d, pressureGap = 0d;
            bool finite = CoupledCoarseFinite(net.PaPerUnit) && net.PaPerUnit > 0d
                && CoupledCoarseFinite(net.FPerQ) && net.FPerQ > 0d;
            for (int g = 0; g < n; g++)
            {
                int c = net.Grilles[g].Port;
                double f;
                flowByCell.TryGetValue(c, out f); flowByCell[c] = f + exact[g];
                finite &= CoupledCoarseFinite(exact[g]) && CoupledCoarseFinite(preFinalLagged[g]);
                laggedGap = Math.Max(laggedGap, Math.Abs(exact[g] - preFinalLagged[g]));
                if (net.Recorded)
                {
                    finite &= CoupledCoarseFinite(net.FRecorded[g]) && CoupledCoarseFinite(net.PortEvalUnits[g]);
                    recordedGap = Math.Max(recordedGap, Math.Abs(exact[g] - net.FRecorded[g]));
                    pressureGap = Math.Max(pressureGap, Math.Abs(p[c] - net.PortEvalUnits[g]) * net.PaPerUnit);
                }
            }
            run.Recorded = net.Recorded;
            run.RecordedGap = net.Recorded && finite ? recordedGap : double.NaN;
            run.LaggedGap = finite ? laggedGap : double.NaN;
            run.PortPressureGap = net.Recorded && finite ? pressureGap : double.NaN;
            b.Append(",\"recorded\":").Append(run.Recorded ? "true" : "false")
                .Append(",\"portCount\":").Append(n);
            DiagnosticNumber(b, "recordedFlowGapSolverUnits", run.RecordedGap);
            DiagnosticNumber(b, "recordedFlowGapM3PerSec", run.RecordedGap / net.FPerQ);
            DiagnosticNumber(b, "preFinalLaggedFlowGapSolverUnits", run.LaggedGap);
            DiagnosticNumber(b, "preFinalLaggedFlowGapM3PerSec", run.LaggedGap / net.FPerQ);
            DiagnosticNumber(b, "recordedPortPressureGapPa", run.PortPressureGap);
            // Reuse the connectivity already built by the last coarse attempt.
            // Do not rebuild connectivity as a side effect of measurement.
            CoupledCoarseResult last = run.Corrections.Count > 0 ? run.Corrections[run.Corrections.Count - 1] : default(CoupledCoarseResult);
            CoupledDiagnosticGroup[] groups = last.DiagnosticGroups;
            bool hasBasisInfo = run.Corrections.Count > 0 && last.Status != CoupledCoarseStatus.Error
                && last.Reason != "no_prepared_duct_network" && airMoverComponents != null;
            var groupIndex = new Dictionary<int, int>();
            if (groups != null)
                for (int i = 0; i < groups.Length; i++) groupIndex.Add(groups[i].Component, i);
            var excluded = new HashSet<int>();
            if (hasBasisInfo)
                foreach (var pump in nozzlePumps)
                {
                    excluded.Add(AirMoverComponentOf(pump.Inlet));
                    excluded.Add(AirMoverComponentOf(pump.Outlet));
                    if (pump.InletCells != null)
                        foreach (int c in pump.InletCells) excluded.Add(AirMoverComponentOf(c));
                }
            b.Append(",\"ports\":[");
            for (int g = 0; g < Math.Min(n, CoupledDiagnosticPortLimit); g++)
            {
                if (g != 0) b.Append(',');
                int c = net.Grilles[g].Port;
                b.Append("{\"grille\":").Append(g).Append(",\"cell\":").Append(c)
                    .Append(",\"x\":").Append(c % Width).Append(",\"z\":").Append(c / Width)
                    .Append(",\"ductComponent\":").Append(net.GrilleComponent[g])
                    .Append(",\"open\":").Append(net.GrilleIsOpen(g) ? "true" : "false");
                int component = hasBasisInfo ? AirMoverComponentOf(c) : 0;
                string basis = !hasBasisInfo ? "unavailable" : !CoupledCoarseInterior(c) || !(ObstacleMask[c] > 0f)
                    ? "invalid_port_cell" : component <= 0 || component >= airMoverOpenComponents.Count
                    ? "invalid_component" : airMoverOpenComponents[component] ? "open_component"
                    : excluded.Contains(component) ? "nozzle_touched_component"
                    : groupIndex.ContainsKey(component) ? "selected" : "not_selected";
                b.Append(",\"airMoverComponent\":");
                if (hasBasisInfo) b.Append(component); else b.Append("null");
                b.Append(",\"basisStatus\":"); DiagnosticString(b, basis);
                DiagnosticNumber(b, "grilleOpening", net.GrilleOpening[g]);
                DiagnosticNumber(b, "absolutePressurePa", AmbientSurfacePressurePa + p[c] * net.PaPerUnit);
                DiagnosticNumber(b, "exactFlowSolverUnits", exact[g]);
                DiagnosticNumber(b, "recordedFlowSolverUnits", net.Recorded ? net.FRecorded[g] : double.NaN);
                DiagnosticNumber(b, "preFinalLaggedFlowSolverUnits", preFinalLagged[g]);
                DiagnosticNumber(b, "exactFlowM3PerSec", exact[g] / net.FPerQ);
                DiagnosticNumber(b, "recordedFlowM3PerSec", net.Recorded ? net.FRecorded[g] / net.FPerQ : double.NaN);
                b.Append('}');
            }
            b.Append(']');

            // Compare the full cell equation as well as the final selected groups.
            // Nozzle pressure response is NOT included, even on nozzle-touched cells.
            var groupResidual = new CoupledDiagnosticResidual[groups == null ? 0 : groups.Length];
            var all = new CoupledDiagnosticResidual();
            for (int z = 1; z < Height - 1; z++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int c = z * Width + x;
                    if (ObstacleMask[c] <= 0f) continue;
                    double fl = FaceOpenX[c - 1], fr = FaceOpenX[c], fd = FaceOpenZ[c - Width], fu = FaceOpenZ[c];
                    double diag = fl + fr + fd + fu + compAlpha[c] + compBeta[c];
                    if (diag <= 0d) continue;
                    double rhs = (double)compRhs[c] + (double)compAlpha[c] * compPn[c];
                    double f; flowByCell.TryGetValue(c, out f);
                    double r = (double)compRhs[c] + (double)compAlpha[c] * ((double)compPn[c] - p[c])
                        - (double)compBeta[c] * p[c] + fl * ((double)p[c - 1] - p[c])
                        + fr * ((double)p[c + 1] - p[c]) + fd * ((double)p[c - Width] - p[c])
                        + fu * ((double)p[c + Width] - p[c]) - f;
                    double absPa = AmbientSurfacePressurePa + p[c] * net.PaPerUnit;
                    all.Add(r, rhs, absPa);
                    int i;
                    if (groups != null && groupIndex.TryGetValue(airMoverComponents[c], out i))
                        groupResidual[i].Add(r, rhs, absPa);
                }
            b.Append(",\"finalCellResidual\":{"); all.AppendJson(b); b.Append("},\"finalGroupResiduals\":[");
            for (int i = 0; i < groupResidual.Length; i++)
            {
                if (i != 0) b.Append(',');
                b.Append("{\"component\":").Append(groups[i].Component).Append(','); groupResidual[i].AppendJson(b); b.Append('}');
            }
            run.FinalValid = finite && run.Recorded && all.Cells > 0 && all.Invalid == 0;
            for (int i = 0; i < groupResidual.Length; i++)
                if (groupResidual[i].Cells != groups[i].Cells || groupResidual[i].Invalid != 0) run.FinalValid = false;
            b.Append("],\"validFinalSample\":").Append(run.FinalValid ? "true" : "false").Append('}');
            run.SampleJson = b.ToString();
        }
    }
}
