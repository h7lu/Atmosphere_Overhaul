using System;
using AtmosphereOverhaul.Simulation;

internal static partial class Cases
{
    // an entry seed flow above the working limit relaxes the flow
    // limits until it is within, bounded by MaxCuts and StallCuts; settling
    // after a relaxed cut hands over to the flow warm-up once.
    private static void RecoveryFlowWarmupBounds()
    {
        var w = new RecoveryFlowWarmup();
        bool h;
        Check(!w.Active && !w.Relax(500, 40, out h) && !h && w.State() == "none", "unarmed warm-up never relaxes");

        // Within the limit at the first cut: ends without relaxing or handing over.
        w.Arm();
        Check(!w.Relax(12, 40, out h) && !h && !w.Active && w.State() == "settled" && w.TakeLog() == null, "first cut within the limit ends quietly");

        // Tiia: 64.7 Q at a 40 Q limit.
        w.Arm();
        Check(w.Relax(64.7, 40, out h) && !h && w.Relax(55, 40, out h) && !h, "seed above the working limit relaxes");
        Check(!w.Relax(39, 40, out h) && h && !w.Active && w.State() == "settled", "within the limit settles and hands over");
        Check(!w.Relax(500, 40, out h) && !h, "settled warm-up never relaxes again");
        string log = w.TakeLog();
        Check(log != null && log.Contains("armed") && log.Contains("settled") && w.TakeLog() == null, "warm-up log entry and exit");

        // Stall: no new minimum for StallCuts cuts.
        w.Arm();
        Check(w.Relax(60, 40, out h), "stall start");
        for (int i = 0; i < RecoveryFlowWarmup.StallCuts - 1; i++) Check(w.Relax(60, 40, out h), "stall within bound");
        Reject(() => w.Relax(60, 40, out _), "no new minimum in " + RecoveryFlowWarmup.StallCuts + " cuts");
        Check(!w.Active, "stall failure disarms");

        // Timeout: a slowly falling seed above the limit for MaxCuts cuts.
        w.Arm();
        for (int i = 1; i <= RecoveryFlowWarmup.MaxCuts; i++) Check(w.Relax(1000 - i, 40, out h), "timeout within bound");
        Reject(() => w.Relax(1000 - RecoveryFlowWarmup.MaxCuts - 1, 40, out _), "within " + RecoveryFlowWarmup.MaxCuts + " cuts");

        // Non-finite fails and never hands over.
        w.Arm();
        Check(w.Relax(60, 40, out h), "relax before non-finite");
        Reject(() => w.Relax(double.NaN, 40, out _), "non-finite");
        Check(!w.Active, "non-finite disarms");
        w.Arm(); w.Reset();
        Check(!w.Active && w.State() == "none", "reset disarms");

        // The entry peak is the quantity RequireAffineSeed screens, built from
        // a response the way AffineDynamicSolve.Run builds its solver input.
        var s = Fixture(); var layout = AffinePortLayout.Build(s, 25);
        var a = Grid(s, layout, true);
        a.PressureLimitPa = 2000; a.Pressure[6] = 100; a.Pressure[8] = -40;
        double[] full = NativeFlows(s, a.Pressure);
        a.InitialFlow = layout.ProjectFlows(full);
        var atmosphere = Grid(s, layout, true); atmosphere.Pressure = a.Pressure;
        atmosphere.Ports = null; atmosphere.Y = null; atmosphere.F0 = null; atmosphere.InitialFlow = null;
        double peak = AffineDynamicSolve.EntrySeedFlowPeak(atmosphere, s, full);
        Check(peak > 0 && !double.IsNaN(peak), "entry peak from the response layout");
        a.FlowLimitQ = peak;
        Check(GuardedPortBlock.RequireAffineSeed(a, false) == GuardedPortBlock.SeedDisposition.Working, "seed within the entry peak");
        a.FlowLimitQ = peak * 0.999;
        try { GuardedPortBlock.RequireAffineSeed(a, false); throw new Exception("seed above the entry peak accepted"); }
        catch (GuardedPortBlock.SeedEnvelopeException e) { Check(e.Quantity == GuardedPortBlock.SeedQuantity.FlowQ && e.Actual == peak, "entry peak equals the screened seed flow"); }
        full[0] = double.NaN;
        Reject(() => AffineDynamicSolve.EntrySeedFlowPeak(atmosphere, s, full), "invalid inactive/full flow");
    }
}
