using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

internal static class Cases
{
    private static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    private static void Reject(Action action,string reason)
    {
        try{action();}catch(InvalidOperationException e){Check(e.Message.Contains(reason),e.Message);return;}
        throw new Exception("unexpected acceptance: "+reason);
    }
    private sealed class State
    {
        internal float[] X={1f,-0f},Beta={0f,1f},Rhs={3f,-3f},Multiplier={1f,1f},P={0f,0f};
        internal double[] F={0d,0d},Recorded={-0d,0d};
        internal int[] Candidates={6,7};internal int Stamp=-1;internal bool Record;
        internal DynamicStateCheckpoint Snapshot()
        {
            var s=new DynamicStateCheckpoint();s.ArraySlot(()=>X);s.ArraySlot(()=>Beta);s.ArraySlot(()=>Rhs);s.ArraySlot(()=>Multiplier);
            s.ArraySlot(()=>P);s.ArraySlot(()=>F);s.ArraySlot(()=>Recorded);s.ArraySlot(()=>Candidates,v=>Candidates=v);
            s.Scalar(()=>Stamp,v=>Stamp=v);s.Scalar(()=>Record,v=>Record=v);return s;
        }
        internal void Update(){X[0]=.5f;Beta[0]=3;Rhs[0]=1.25f;Multiplier[0]=.5f;Candidates=new[]{8};Stamp=7;}
        internal void Commit(){P[0]=.15625f;F[0]=.3125;Recorded[0]=F[0];Record=true;}
    }
    private static void Rollback(string phase)
    {
        var s=new State();var originalCandidates=s.Candidates;var checkpoint=s.Snapshot();
        s.Update();if(phase=="Record")s.Commit();
        Check(!checkpoint.Matches(),"mutation not detected");checkpoint.Restore();
        Check(checkpoint.Matches()&&ReferenceEquals(originalCandidates,s.Candidates)&&!s.Record,"rollback state");
        Console.WriteLine("rollback "+phase+" PASS");
    }
    private static void Terminal()
    {
        var s=new State();s.Update();var accepted=s.Snapshot();s.X[0]=.25f;s.Multiplier[0]=.25f;s.Rhs[0]=.5f;
        Check(!accepted.Matches(),"terminal probe no mutation");accepted.Restore();
        Check(accepted.Matches()&&s.X[0]==.5f&&s.Rhs[0]==1.25f,"terminal probe did not retain accepted state");
        Console.WriteLine("terminal restore PASS");
    }
    private static void Reset()
    {
        float[] basis={1f,.5f}, multiplier={.25f,.5f}, represented={.25f,.25f};
        DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented);
        var cp=new DynamicStateCheckpoint();cp.ArraySlot(()=>multiplier);cp.ArraySlot(()=>represented);
        multiplier[0]=multiplier[1]=1;Reject(()=>DynamicOperatorEpoch.RequireChokeRepresentation(basis,multiplier,represented),"choke representation mismatch");
        cp.Restore();Check(cp.Matches(),"reset rollback");
        Console.WriteLine("reset rejection PASS");
    }
    public static void Main()
    {
        Rollback("Update");Rollback("Record");Terminal();Reset();
        Console.WriteLine("4/4 B03b transaction cases passed");
    }
}
