using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

internal static partial class Cases
{
    // with a guard domain, a sealed cell outside it may exceed the
    // pressure envelope at entry and during the solve; a cell inside it still
    // stops the solve. Non-finite pressure stops it anywhere.
    private static void PressureGuardDomain()
    {
        GuardedPortBlock.Input Build(float seed18, float rhs18)
        {
            var s = Fixture(); var l = AffinePortLayout.Build(s, 25); var g = Grid(s, l, true);
            // Cell 18: an isolated sealed room with no faces and no port.
            g.Mask[18] = 1; g.Alpha[18] = 2; g.Omega[18] = 1f; g.Pressure[18] = seed18; g.Rhs[18] = rhs18;
            return g;
        }
        var domain = new bool[25];
        foreach (int c in new[] { 6, 7, 8, 11 }) domain[c] = true;

        // Entry screen.
        var a = Build(2500f, 0f);
        RejectSeed(() => GuardedPortBlock.RequireAffineSeed(a, false), GuardedPortBlock.SeedQuantity.PressurePa, 18, 2500, 2000);
        a.PressureGuardCells = domain;
        Check(GuardedPortBlock.RequireAffineSeed(a, false) == GuardedPortBlock.SeedDisposition.Working, "unguarded sealed cell above the envelope admitted");
        a.Pressure[11] = 2001f;
        RejectSeed(() => GuardedPortBlock.RequireAffineSeed(a, false), GuardedPortBlock.SeedQuantity.PressurePa, 11, 2001, 2000);
        a.Pressure[11] = 0f; a.Pressure[18] = float.NaN;
        Reject(() => GuardedPortBlock.RequireAffineSeed(a, false), "nonfinite initial pressure");
        a.Pressure[18] = 0f; a.PressureGuardCells = new bool[24];
        Reject(() => GuardedPortBlock.RequireAffineSeed(a, false), "pressure guard domain shape");

        // During the solve: one SOR sweep drives p18 from 0 to rhs/alpha = 2500.
        a = Build(0f, 5000f);
        Reject(() => GuardedPortBlock.SolveAffine(a), "pressure envelope cell=18");
        a = Build(0f, 5000f); a.PressureGuardCells = domain;
        var v = GuardedPortBlock.SolveAffine(a);
        Check(v.Pressure[18] == 2500f, "unguarded sealed cell still solved");
        Check(v.Frames.All(f => f.MaxPressurePa < 2000), "frame peak covers the guarded domain");
        // A duct-coupled cell above the envelope still stops the solve.
        a = Build(0f, 0f); a.PressureGuardCells = domain; a.Rhs[11] = 9000f; // p11 = rhs/(alpha+face) = 3000
        Reject(() => GuardedPortBlock.SolveAffine(a), "pressure envelope cell=11");

        // an 11 kPa seed whose seed flow is about 23 Q. The suspended
        // domain (all false) skips the pressure screen; the working-flow limit
        // 20 Q still stops it, MaxQ admits it. Non-finite pressure still stops.
        a = Build(11000f, 0f); a.PressureGuardCells = new bool[25];
        a.InitialFlow[0] = 23d * a.FPerQ;
        a.FlowLimitQ = 20d;
        RejectSeed(() => GuardedPortBlock.RequireAffineSeed(a, false), GuardedPortBlock.SeedQuantity.FlowQ, 0, 23, 20);
        a.FlowLimitQ = GuardedPortBlock.MaxQ;
        Check(GuardedPortBlock.RequireAffineSeed(a, false) == GuardedPortBlock.SeedDisposition.Working, "pressure warm-up seed admitted under MaxQ");
        a.Pressure[18] = float.NaN;
        Reject(() => GuardedPortBlock.RequireAffineSeed(a, false), "nonfinite initial pressure");
    }
}
