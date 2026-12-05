using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private static void DiagnosticFailureAndPressureMean()
        {
            var e = Fixture(new[]{7,8});
            var d = e.Net(new[]{7}, new[]{new[]{0}}, new[]{0d});
            e.Ducts = d;
            e.StartCoupledDiagnostics(0);
            var settings = new LocalAtmosphereSettings();
            void Run() => e.SolveCoupledCompressibleIterations(1, settings, 0,
                e.compAlpha, e.compBeta, e.compPn, e.compRhs, ExperimentalDuctSolverMode.RhsOnly, -1);
            d.Fs[0] = double.NaN;
            bool threw = false;
            try { Run(); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "expected injected solve failure");
            d.Fs[0] = 0;
            Run();
            using (var json = JsonDocument.Parse(e.ExportCoupledDiagnostics(0, 1)))
            {
                var summary = json.RootElement.GetProperty("summary");
                Check(summary.GetProperty("failedCoupledSolves").GetInt64() == 1, "failure counted");
                Check(summary.GetProperty("completedCoupledSolves").GetInt64() == 1, "only completed runs counted");
                var samples = json.RootElement.GetProperty("samples");
                Check(samples.GetArrayLength() == 1 && samples[0].GetProperty("solve").GetInt64() == 1,
                    "first successful solve keeps ordinal 1");
                Check(samples[0].GetProperty("validFinalSample").GetBoolean(), "first valid sample");
            }
            // A failure after sample 1 must not consume the next sample slot either.
            for (int i=0;i<8;i++) Run();
            d.Fs[0] = double.NaN; threw = false;
            try { Run(); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "second injected failure");
            d.Fs[0] = 0; Run();
            using (var json = JsonDocument.Parse(e.ExportCoupledDiagnostics(0, 10)))
            {
                var samples = json.RootElement.GetProperty("samples");
                Check(samples.GetArrayLength() == 2 && samples[1].GetProperty("solve").GetInt64() == 10,
                    "sample 10 preserved after failure");
            }
            const double pressure = 101325.24000001312;
            var r = new CoupledDiagnosticResidual();
            for (int i=0;i<3;i++) r.Add(0, 1, pressure);
            var b = new StringBuilder("{"); r.AppendJson(b); b.Append('}');
            using (var json = JsonDocument.Parse(b.ToString()))
                Check(json.RootElement.GetProperty("meanAbsolutePressurePa").GetDouble() == pressure,
                    "constant-pressure mean inside extrema");
            r = default; b.Clear().Append('{'); r.AppendJson(b); b.Append('}');
            using (var json = JsonDocument.Parse(b.ToString()))
                Check(json.RootElement.GetProperty("meanAbsolutePressurePa").ValueKind == JsonValueKind.Null,
                    "empty pressure mean remains null");
        }

        private static void CheckProfilerSnapshot(long? expectedCount = null)
        {
            using var json = JsonDocument.Parse(LocalAtmosphereProfiler.ExportJson(0));
            var solver = json.RootElement.GetProperty("solver");
            long count = solver.GetProperty("compressibleSolveCount").GetInt64();
            long paths = solver.GetProperty("pathCounts").EnumerateObject().Sum(x => x.Value.GetInt64());
            Check(paths == count, "solve/path counts from one snapshot");
            Check(solver.GetProperty("sweepSampleCount").GetInt64() == Math.Min(count,512), "sweep ring count");
            if (count > 0)
                foreach (string key in new[]{"meanSweeps","sweepMedian","sweepP95","sweepP99","lastSweeps","maximumSweeps"})
                    Near(solver.GetProperty(key).GetDouble(),24);
            var evt = json.RootElement.GetProperty("events").EnumerateArray().Single(v => v.GetProperty("name").GetString() == "sorPass");
            long n = evt.GetProperty("invocations").GetInt64();
            var timing = evt.GetProperty("timingMs");
            Check(timing.GetProperty("percentileSamples").GetInt64() == Math.Min(n,512), "event ring count");
            if (n > 0)
            {
                double total = timing.GetProperty("inclusiveTotal").GetDouble();
                Near(total/n,timing.GetProperty("inclusiveMean").GetDouble(),1e-8);
                Check(timing.GetProperty("median").GetDouble() > 0 && timing.GetProperty("p99").GetDouble() > 0,
                    "only fully written positive timing samples");
            }
            if (expectedCount.HasValue) Check(count == expectedCount.Value && n == expectedCount.Value, "final exact totals");
        }

        private static void ProfilerConcurrentSnapshot()
        {
            LocalAtmosphereProfiler.SetMode(LocalAtmosphereProfileMode.Detailed, default);
            try
            {
                const int writers = 4, iterations = 1024;
                int generation = LocalAtmosphereProfiler.ActiveGeneration;
                using var start = new ManualResetEventSlim(false);
                Task[] tasks = Enumerable.Range(0,writers).Select(_ => Task.Run(() =>
                {
                    start.Wait();
                    for (int i=0;i<iterations;i++)
                    {
                        using (LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.SorPass))
                            Thread.SpinWait(1000);
                        LocalAtmosphereProfiler.RecordSolve(generation, LocalAtmosphereSolverPath.CoupledCoarseSor,24,0,false);
                    }
                })).ToArray();
                var all = Task.WhenAll(tasks);
                start.Set();
                do { CheckProfilerSnapshot(); } while (!all.IsCompleted);
                all.GetAwaiter().GetResult();
                CheckProfilerSnapshot(writers*iterations);
                // Old-generation records/scopes cannot contaminate the reset session.
                var old = LocalAtmosphereProfiler.Begin(LocalAtmosphereProfileEvent.SorPass);
                LocalAtmosphereProfiler.Reset(default);
                old.Dispose();
                LocalAtmosphereProfiler.RecordSolve(generation, LocalAtmosphereSolverPath.CoupledCoarseSor,24,0,false);
                CheckProfilerSnapshot(0);
            }
            finally { LocalAtmosphereProfiler.SetMode(LocalAtmosphereProfileMode.Off, default); }
        }
    }
}
