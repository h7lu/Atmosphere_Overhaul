using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class JobDriver_WindKnockedDown : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return true;
        }

        public override void SetInitialPosture()
        {
            pawn.jobs.posture = PawnPosture.LayingOnGroundNormal;
            PortraitsCache.SetDirty(pawn);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            Toil lie = ToilMaker.MakeToil("WindKnockedDown");
            lie.initAction = () =>
            {
                if (pawn.pather != null) pawn.pather.StopDead();
                pawn.jobs.posture = PawnPosture.LayingOnGroundNormal;
            };
            lie.defaultCompleteMode = ToilCompleteMode.Delay;
            lie.defaultDuration = Mathf.Max(1, job.count);
            yield return lie;
        }
    }
}
