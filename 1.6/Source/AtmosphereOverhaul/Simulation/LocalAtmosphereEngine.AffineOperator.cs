using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        // Assemble the represented live fields only under the caller's current
        // preparation/engine ownership. Explicit limits and support come from
        // its policy; no fixture or diagnostic authority is created here.
        private GuardedPortBlock.Input BuildPreparedAffineInput(int iterations,
            float[] alpha,float[] beta,float[] pn,float[] effectiveRhs,float[] omega,
            int[][] groups,int[] extraBlock,double pressureLimit,double flowLimit,bool discardStoreFloor)
        {
            DynamicCheckChoke(beta);
            return new GuardedPortBlock.Input {Width=Width,Height=Height,Sweeps=iterations,Pressure=Pressure.Read,
                Mask=ObstacleMask,Alpha=alpha,Beta=beta,Pn=pn,Rhs=effectiveRhs,X=FaceOpenX,Z=FaceOpenZ,Omega=omega,
                CoarseGroups=groups,AdditionalBlockCells=extraBlock,PressureLimitPa=pressureLimit,FlowLimitQ=flowLimit,
                DiscardPortStoreFloorTrial=discardStoreFloor};
        }

        private static bool SameAffineRow(ReadOnlySpan<float> row,float[] live) =>
            live!=null && System.Runtime.InteropServices.MemoryMarshal.AsBytes(row).SequenceEqual(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<float>)live));

        // One Native coefficient transition using the existing choke law.
        // Source/support hooks run after choke and before publishing the
        // represented arrays to the detached epoch. No Record, fallback,
        // retry or rollback here: the outer transaction owns them.
        private float[] AdvancePreparedAffineRows(DynamicGuardedSolve.ScopedUpdate rows,
            float[] beta,float[] rhs,float[] effectiveRhs,float h,float dt,float toSolver,float k,
            Action beforeChoke,Func<float[],float[]> afterChoke,
            DynamicGuardedSolve.Update detached=null,Action<DynamicGuardedSolve.Update,float[]> beforeCopy=null,
            Action requireSupport=null)
        {
            PreparationNeed(SameAffineRow(rows.X,FaceOpenX)&&SameAffineRow(rows.Z,FaceOpenZ)
                &&SameAffineRow(rows.Beta,beta)&&SameAffineRow(rows.Rhs,effectiveRhs),"live/scratch epoch mismatch");
            DynamicRequireUpdateState(beta,chokeCandidateStamp);
            beforeChoke?.Invoke();
            // Only callbacks accepting a mutable array need an isolated pressure copy.
            var updatePressure=afterChoke!=null ? rows.Pressure.ToArray() : null;
            DynamicApplyChoke(rows.Pressure,beta,rhs,h,dt,toSolver,k,_=>{});
            requireSupport?.Invoke();
            var nextRhs=afterChoke==null?rhs:afterChoke(updatePressure);
            PreparationNeed(nextRhs!=null && nextRhs.Length==Size,"invalid updated affine RHS");
            beforeCopy?.Invoke(detached,nextRhs);
            PreparationNeed(FaceOpenX?.Length==Size && FaceOpenZ?.Length==Size && beta?.Length==Size &&
                nextRhs.Length==Size && rows.Pressure.Length==Size && rows.X.Length==Size &&
                rows.Z.Length==Size && rows.Beta.Length==Size && rows.Rhs.Length==Size,"updated affine row shape");
            FaceOpenX.AsSpan().CopyTo(rows.X); FaceOpenZ.AsSpan().CopyTo(rows.Z);
            beta.AsSpan().CopyTo(rows.Beta); nextRhs.AsSpan().CopyTo(rows.Rhs);
            return nextRhs;
        }

        // Detached solver output is not Record authority. Compare the accepted
        // terminal represented fields with the live operands and evaluate the
        // actual Native flow once more, before the caller's boundary-law and
        // Record policy checks. Caller owns the immutable/support checks.
        private double[] RequirePreparedAffineTerminal(DuctNetwork net,AffineDynamicSolve.Result result,
            long serial,DynamicStateCheckpoint pressureBefore,float[] beta,float[] effectiveRhs)
        {
            var final=result.Solve.Final;
            PreparationNeed(result.Generation==serial && pressureBefore.Matches() && SameAffineRow(final.X,FaceOpenX)
                && SameAffineRow(final.Z,FaceOpenZ)&&SameAffineRow(final.Beta,beta)&&SameAffineRow(final.Rhs,effectiveRhs),
                "terminal represented state");
            var exact=new double[net.Grilles.Length]; net.EvaluateFlows(final.Pressure,exact,null);
            PreparationNeed(DynamicStateCheckpoint.Equal(exact,result.FullFlow),"terminal exact flow");
            return exact;
        }
    }
}
