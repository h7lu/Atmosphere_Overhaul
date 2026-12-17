using System;
using AtmosphereOverhaul.Simulation;

internal static partial class Cases
{
    // the pressure warm-up suspends the envelope until the
    // duct-coupled peak is below MaxPa, bounded by MaxCuts and StallCuts.
    private static void RecoveryPressureWarmupBounds()
    {
        var w = new RecoveryPressureWarmup();
        Check(!w.Active && !w.Suspend(5000) && w.State() == "none", "unarmed warm-up never suspends");

        w.Arm(2600, "(1,1)");
        Check(w.Active && w.Suspend(2500) && w.Suspend(2400), "falling peak keeps the envelope suspended");
        Check(!w.TakeHandoff(), "no handoff while active");
        Check(!w.Suspend(1999) && !w.Active && w.State() == "settled", "below the envelope settles");
        Check(w.TakeHandoff() && !w.TakeHandoff(), "settling hands over to the flow warm-up once");
        Check(!w.Suspend(5000), "settled warm-up never suspends again");
        string log = w.TakeLog();
        Check(log != null && log.Contains("armed") && log.Contains("settled") && w.TakeLog() == null, "warm-up log entry and exit");

        // Stall: no new minimum for StallCuts cuts.
        w.Arm(3000, "(2,2)");
        for (int i = 0; i < RecoveryPressureWarmup.StallCuts - 1; i++) Check(w.Suspend(3000), "stall within bound");
        Reject(() => w.Suspend(3000), "no new minimum in " + RecoveryPressureWarmup.StallCuts + " cuts");
        Check(!w.Active, "stall failure disarms");

        // Timeout: a slowly falling peak above the envelope for MaxCuts cuts.
        w.Arm(4000, "(3,3)");
        for (int i = 1; i <= RecoveryPressureWarmup.MaxCuts; i++) Check(w.Suspend(4000 - i), "timeout within bound");
        Reject(() => w.Suspend(4000 - RecoveryPressureWarmup.MaxCuts - 1), "within " + RecoveryPressureWarmup.MaxCuts + " cuts");

        // A temporary rise is allowed while a new minimum keeps coming.
        w.Arm(3000, "(4,4)");
        Check(w.Suspend(2900) && w.Suspend(2950) && w.Suspend(2800), "temporary rise within the stall bound");
        Reject(() => w.Suspend(double.NaN), "non-finite");
        Check(!w.Active, "non-finite disarms");

        w.Arm(3000, "(5,5)"); w.Reset();
        Check(!w.Active && w.State() == "none" && !w.TakeHandoff(), "reset disarms");
        // Failure never hands over.
        w.Arm(3000, "(6,6)");
        Reject(() => w.Suspend(double.NaN), "non-finite");
        Check(!w.TakeHandoff(), "failure does not hand over");

        // handoff: a flow warm-up armed at the settling cut starts
        // from that cut (strictly falling flow within the working limit).
        var flow = new RecoveryWarmup(); flow.Arm();
        Check(flow.Limit(new[] { 12d }, new[] { 15d }, 1d, 4d, 20d) == 20d && flow.State() == "active 1/" + RecoveryWarmup.Cuts, "flow warm-up runs after the handoff");
        Check(flow.Limit(new[] { 3d }, new[] { 12d }, 1d, 4d, 20d) == 4d && flow.State() == "settled", "flow warm-up settles after the handoff");
    }
}
