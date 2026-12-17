using AtmosphereOverhaul.Gases;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases.Workers
{
    public sealed class GasWorker_DeadlifeDustSteadyEffects : AtmosphereGasWorker
    {
        private const int SteadyEffectIntervalTicks = 50;

        public override int TickInterval
        {
            get { return SteadyEffectIntervalTicks; }
        }

        public override void TickRareEffects(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
            if (context.Map == null || !ModsConfig.AnomalyActive)
            {
                return;
            }

            AtmosphereGasDef def = gasState.Def;
            context.Manager.ForEachCellAboveThreshold(def, delegate(IntVec3 cell, float density)
            {

                float chance = AtmosphereGasDef.DensityScale(density / Mathf.Max(1f, def.maxDensity), def.densityContrast);
                if (chance < 1f && !Rand.Chance(chance)) return;
                GasUtility.DoSteadyEffects(cell, context.Map);
            });
        }
    }
}
