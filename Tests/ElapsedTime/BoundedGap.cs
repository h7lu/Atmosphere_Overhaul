using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

sealed partial class Trial
{
    DynamicGuardedSolve.Result BoundedStep(GuardedPortBlock.Input a,DynamicOperatorEpoch.Topology topology)
    {
        a.JacobiWeight=1;
        a.DiscardPortStoreFloorTrial=false;
        var result=DynamicGuardedSolve.RunAffine(a,topology,u=>{},(v,f)=>net.EvaluateFlows(v,f,null),interiorMic:true);
        // With no nonport grid the preflight selects MIC, even for four cells.
        Check(result.Schedule==DynamicGuardedSolve.InteriorSchedule && result.Transitions.Count==6 &&
            result.BoundedBuilds==0 && result.MicRows==4 && result.MicCapped==0 && result.MicSteps<=24*64 &&
            result.Windows.Sum(w=>w.Solve.Frames.Count)==24,"bounded gap work");
        Check(result.Windows.SelectMany(w=>w.Solve.Frames).All(f=>!f.BlockSkippedEnergy && !f.CoarseSkippedEnergy &&
            (f.ResidualGuardUsed ? f.BlockResidualAfter<=f.BlockResidualLimit : f.EnergyUpper<=0)),"bounded stores");
        return result;
    }

    // One command at a clean boundary. No edit, extra source or callback inside the gap.
    static void BoundedGap()
    {
        var fine=new Trial(); var merged=new Trial();
        foreach(var x in new[]{fine,merged})
        {
            x.net.FanSpeed[0]=0;
            x.Step(6,6); x.Step(6,6);
            x.net.FanSpeed[0]=1;
        }
        Check(fine.p.SequenceEqual(merged.p) && fine.t.SequenceEqual(merged.t) &&
            fine.pending.SequenceEqual(merged.pending) && fine.volume.SequenceEqual(merged.volume) &&
            fine.accepted.SequenceEqual(merged.accepted),"different starts");
        double initial=fine.volume[1], heat=fine.accepted[2];
        fine.Step(6,6);
        double middle=fine.net.GrilleQ[1];
        fine.Step(6,6);
        merged.Step(12,12);
        foreach(var x in new[]{fine,merged})
        {
            double tail=x.pending.Sum(z=>Math.Abs((double)z));
            Check(x.tick==24 && x.peak<=2000 && x.peakQ<=40 && x.maxRecordQ<=4 &&
                x.pressureErrorBound<.01 && x.maxBalance<1e-10 && Math.Abs(x.proposed-x.consumed-tail)<1e-12 &&
                Math.Abs(x.net.FanSpin(0)-(1-Math.Exp(-.2)))<1e-7,"elapsed and numerical controls");
            Console.WriteLine($"steps={x.steps} terminalQ={x.net.GrilleQ[1]:R} signed={x.volume[1]-initial:R} " +
                $"accepted={x.accepted[2]-heat:R} pending={tail:R} boundPa={x.pressureErrorBound:R}");
        }
        // Witness of temporal non-equivalence, not an acceptance threshold for a new clock.
        Check(middle<0 && fine.net.GrilleQ[1]>0 && merged.net.GrilleQ[1]>0 &&
            fine.volume[1]<merged.volume[1] && fine.accepted[2]<merged.accepted[2],"lost interval counterexample");
        Console.WriteLine($"midpointQ={middle:R} bounded gap counterexample PASS");
    }
}
