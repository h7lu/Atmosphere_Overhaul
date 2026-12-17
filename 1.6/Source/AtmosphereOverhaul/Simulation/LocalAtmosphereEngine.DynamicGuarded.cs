using System;
using System.IO;
using AtmosphereOverhaul.RimWorld;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private static void DynamicNeed(bool ok,string reason)
        { if(!ok)throw new InvalidOperationException("DynamicGuardedNative: "+reason); }
        private DynamicStateCheckpoint DynamicChokeCheckpoint(float[] beta,float[] rhs)
        {
            var c=new DynamicStateCheckpoint();
            c.ArraySlot(()=>FaceOpenX);c.ArraySlot(()=>FaceOpenZ);c.ArraySlot(()=>beta);c.ArraySlot(()=>rhs);
            c.ArraySlot(()=>chokeX,v=>chokeX=v);c.ArraySlot(()=>chokeZ,v=>chokeZ=v);c.ArraySlot(()=>chokeSky,v=>chokeSky=v);
            c.ArraySlot(()=>chokeBaseX,v=>chokeBaseX=v);c.ArraySlot(()=>chokeBaseZ,v=>chokeBaseZ=v);c.ArraySlot(()=>chokeBaseSky,v=>chokeBaseSky=v);
            c.ArraySlot(()=>chokeCandidate,v=>chokeCandidate=v);c.ArraySlot(()=>chokeHoleCells,v=>chokeHoleCells=v);
            c.Scalar(()=>chokeCandidateStamp,v=>chokeCandidateStamp=v);c.Scalar(()=>chokeAny,v=>chokeAny=v);c.Scalar(()=>chokeActive,v=>chokeActive=v);
            return c;
        }
        private void DynamicCheckChoke(float[] beta)
        {
            DynamicNeed(chokeActive,"choke disabled");
            DynamicOperatorEpoch.RequireChokeRepresentation(chokeBaseX,chokeX,FaceOpenX);
            DynamicOperatorEpoch.RequireChokeRepresentation(chokeBaseZ,chokeZ,FaceOpenZ);
            DynamicOperatorEpoch.RequireChokeRepresentation(chokeBaseSky,chokeSky,beta);
        }
        private static bool DynamicUnit(float[] a)
        { foreach(float v in a)if(v!=1f)return false;return true; }
        private bool DynamicRequireUpdateState(float[] beta,int oldStamp)
        {
            DynamicCheckChoke(beta);
            // Do not allow EnsureChokeCandidates to erase retained multipliers
            // after BeginChoke applied them. Unit reset is harmless; nonunit
            // reset is a detected unsupported transition, not silently repaired.
            bool reset=oldStamp!=enclosureStamp||enclosureStamp<0;
            DynamicNeed(!reset||(DynamicUnit(chokeX)&&DynamicUnit(chokeZ)&&DynamicUnit(chokeSky)),
                "candidate reset would discard represented nonunit multiplier");
            return reset;
        }
        private void DynamicRequireUpdatedState(float[] beta,float[] rhs,float reported)
        {
            DynamicCheckChoke(beta);
            foreach(float value in rhs)DynamicNeed(!float.IsNaN(value)&&!float.IsInfinity(value),"nonfinite updated RHS");
            DynamicNeed(!float.IsNaN(reported)&&!float.IsInfinity(reported)&&reported>=0,"invalid choke change");
        }
        private float DynamicApplyChoke(ReadOnlySpan<float> p,float[] beta,float[] rhs,float h,float dt,float toSolver,float k,
            Action<float> observe)
        {
            float reported=UpdateChoke(p,rhs,beta,h,dt,1f/toSolver,k);
            observe(reported);
            DynamicRequireUpdatedState(beta,rhs,reported);
            return reported;
        }
    }
}
