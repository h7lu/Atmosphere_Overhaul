using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases.Workers
{
    public sealed class GasWorker_VanillaPawnGasEffects : AtmosphereGasWorker
    {
        private const int PawnEffectIntervalTicks = 50;

        private const int WorkerTickInterval = 5;
        private int pawnCursor;

        public override int TickInterval
        {
            get { return WorkerTickInterval; }
        }

        public override void TickRareEffects(AtmosphereGasWorkerContext context, AtmosphereGasState gasState)
        {
            if (context.Map == null || context.Map.mapPawns == null)
            {
                return;
            }

            var pawns = context.Map.mapPawns.AllPawnsSpawned;
            int pawnCount = pawns.Count;
            if (pawnCount == 0)
            {
                pawnCursor = 0;
                return;
            }

            int pawnsPerCall = Mathf.Max(1, Mathf.CeilToInt((float)pawnCount * WorkerTickInterval / PawnEffectIntervalTicks));
            if (pawnCursor >= pawnCount)
            {
                pawnCursor = 0;
            }

            for (int processed = 0; processed < pawnsPerCall && processed < pawnCount; processed++)
            {
                if (pawnCursor >= pawnCount)
                {
                    pawnCursor = 0;
                }

                Pawn pawn = pawns[pawnCursor];
                pawnCursor++;
                if (pawn == null || pawn.DestroyedOrNull())
                {
                    continue;
                }

                ApplyPawnGasEffects(pawn);
            }
        }

        private static float? deadlifeContrast;
        private static float DeadlifeContrast
        {
            get
            {
                if (!deadlifeContrast.HasValue)
                {
                    AtmosphereGasDef def = DefDatabase<AtmosphereGasDef>.GetNamedSilentFail("AO_DeadlifeDust");
                    deadlifeContrast = def != null ? def.densityContrast : 0f;
                }
                return deadlifeContrast.Value;
            }
        }

        private static void ApplyPawnGasEffects(Pawn pawn)
        {
            if (!pawn.Spawned)
            {
                return;
            }

            Map map = pawn.Map;
            IntVec3 position = pawn.Position;

            if (map.gasGrid == null || !map.gasGrid.AnyGasAt(position))
            {
                return;
            }

            if (ModsConfig.AnomalyActive && position.GasDensity(map, GasType.RotStink) > 0
                && !AtmosphereOverhaul.Pawns.BreathingGear.SupplyingNow(pawn)
                && (pawn.RaceProps.Animal || pawn.RaceProps.Humanlike)
                && (!pawn.IsMutant || !pawn.mutant.Def.isImmuneToInfections)
                && !pawn.RaceProps.isImmuneToInfections
                && !pawn.health.hediffSet.HasHediff(HediffDefOf.LungRotExposure)
                && HasAnyLungRotAffectedBodyPart(pawn))
            {
                pawn.health.AddHediff(HediffDefOf.LungRotExposure);
            }

            if (ModsConfig.BiotechActive)
            {
                byte density = position.GasDensity(map, GasType.ToxGas);
                if (density > 0)
                {
                    float factor = (float)density / 255f;
                    Hediff toxicBuildup = pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.ToxicBuildup);
                    if (toxicBuildup != null && toxicBuildup.CurStageIndex == toxicBuildup.def.stages.Count - 1)
                    {
                        factor *= 0.25f;
                    }

                    if (GasUtility.IsAffectedByExposure(pawn) && !pawn.health.hediffSet.HasHediff(HediffDefOf.ToxGasExposure))
                    {
                        pawn.health.AddHediff(HediffDefOf.ToxGasExposure);
                    }

                    ToxicUtility.DoPawnToxicDamage(pawn, factor);
                }
            }

            if (ModsConfig.AnomalyActive && position.GasDensity(map, GasType.DeadlifeDust) > 0 && pawn.IsShambler)
            {
                HediffComp_DisappearsAndKills disappears = pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Shambler)?.TryGetComp<HediffComp_DisappearsAndKills>();
                if (disappears != null)
                {

                    float scale = AtmosphereGasDef.DensityScale(position.GasDensity(map, GasType.DeadlifeDust) / 255f, DeadlifeContrast);
                    disappears.ticksToDisappear = Mathf.Max(disappears.ticksToDisappear, Mathf.RoundToInt(15000f * scale));
                }
            }
        }

        private static bool HasAnyLungRotAffectedBodyPart(Pawn pawn)
        {
            IEnumerable<BodyPartRecord> parts = GasUtility.GetLungRotAffectedBodyParts(pawn);
            if (parts == null)
            {
                return false;
            }

            foreach (BodyPartRecord _ in parts)
            {
                return true;
            }

            return false;
        }
    }
}
