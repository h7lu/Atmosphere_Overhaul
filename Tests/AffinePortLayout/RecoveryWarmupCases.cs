using System;
using AtmosphereOverhaul.Simulation;

internal static partial class Cases
{
    private static void ExpectWarmupFailure(Action act,string reason)
    {
        try { act(); } catch(InvalidOperationException e) { Check(e.Message.Contains(reason),"warm-up reason: "+e.Message); return; }
        throw new Exception("warm-up accepted: "+reason);
    }

    // fan-rated GeneralDuct screen and the session-local warm-up.
    private static void RecoveryWarmupScreen()
    {
        // Rating is 1.5 Q per fan at full speed, factor 1.5: one fan stays at 4 Q.
        Check(RecoveryWarmup.FanRatedLimit(4,40,0)==4,"no fan keeps the default");
        Check(RecoveryWarmup.FanRatedLimit(4,40,1)==4,"one fan 2.25 Q stays at the default");
        Check(RecoveryWarmup.FanRatedLimit(4,40,2)==4.5,"two fans 4.5 Q");
        Check(RecoveryWarmup.FanRatedLimit(4,40,12)==27,"twelve fans 27 Q");
        Check(RecoveryWarmup.FanRatedLimit(4,40,100)==40,"working limit cap");
        Check(RecoveryWarmup.FanRatedLimit(4,400,1000)==GuardedPortBlock.MaxQ,"MaxQ cap");
        Check(RecoveryWarmup.FanRatedLimit(4,2,5)==4,"invalid working limit keeps the default");

        // Unarmed (cold load or no activation): normal screen, no log.
        var w=new RecoveryWarmup();
        Check(w.Limit(new[]{20d},new[]{30d},1,4,40)==4 && w.TakeLog()==null && w.State()=="none","unarmed warm-up");

        // Tiia shape: 34 -> 7.6 -> 3 settles; later cuts use the normal screen.
        w.Arm();
        Check(w.Limit(new[]{7.615,-5.891},new[]{30.4,-34.2},1,4,40)==40 && w.State()=="active 1/10","first warm-up cut");
        Check(w.Limit(new[]{6.0},new[]{7.615},1,4,40)==40,"second warm-up cut");
        Check(w.Limit(new[]{3.0*2},new[]{6.0},2,4,40)==4 && w.State()=="settled","settled warm-up");
        Check(w.TakeLog().Contains("settled") && w.TakeLog()==null,"warm-up log");
        Check(w.Limit(new[]{9d},new[]{3d},1,4,40)==4,"normal screen after settling");

        // Any increase quarantines.
        w.Arm(); w.Limit(new[]{8d},new[]{10d},1,4,40);
        ExpectWarmupFailure(()=>w.Limit(new[]{8d},new[]{8d},1,4,40),"did not decrease");
        Check(w.State()=="none" && w.TakeLog().Contains("FAILED"),"failed warm-up disarms");

        // Above the working limit quarantines.
        w.Arm();
        ExpectWarmupFailure(()=>w.Limit(new[]{41d},new[]{60d},1,4,40),"working limit");

        // Not settled within ten cuts quarantines.
        w.Arm();
        double q=30;
        for(int i=0;i<RecoveryWarmup.Cuts;i++) { Check(w.Limit(new[]{q-1},new[]{q},1,4,40)==40,"warm-up cut "+i); q-=1; }
        ExpectWarmupFailure(()=>w.Limit(new[]{q-1},new[]{q},1,4,40),"within 10 cuts");
    }
}
