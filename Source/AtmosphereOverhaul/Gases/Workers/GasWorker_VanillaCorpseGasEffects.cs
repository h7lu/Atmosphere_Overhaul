using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases.Workers
{
    public sealed class GasWorker_VanillaCorpseGasEffects : AtmosphereGasWorker
    {
        private const int CorpseEffectIntervalTicks = 250;

        private const int WorkerTickInterval = 10;
        private int corpseCursor;

        public override int TickInterval
        {
            get { return WorkerTickInterval; }
        }

        public override void TickRareEffects(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {

            return;
#pragma warning disable CS0162
            if (context.Map == null)
            {
                return;
            }

            List<Thing> corpses = context.Map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse);
            int corpseCount = corpses.Count;
            if (corpseCount == 0)
            {
                corpseCursor = 0;
                return;
            }

            int corpsesPerCall = Mathf.Max(1, Mathf.CeilToInt((float)corpseCount * WorkerTickInterval / CorpseEffectIntervalTicks));
            if (corpseCursor >= corpseCount)
            {
                corpseCursor = 0;
            }

            for (int processed = 0; processed < corpsesPerCall && processed < corpseCount; processed++)
            {
                if (corpseCursor >= corpseCount)
                {
                    corpseCursor = 0;
                }

                Corpse corpse = corpses[corpseCursor] as Corpse;
                corpseCursor++;
                if (corpse != null && !corpse.DestroyedOrNull())
                {
                    GasUtility.CorpseGasEffectsTickRare(corpse);
                }
            }
#pragma warning restore CS0162
        }
    }
}
