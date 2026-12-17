using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using DubsBadHygiene;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.DBH
{
        public static class DbhFetching
    {
        private static readonly Dictionary<ThingDef, bool> sourceDefs = new Dictionary<ThingDef, bool>();

        public static bool IsSourceDef(ThingDef def)
        {
            if (def == null) return false;
            if (sourceDefs.TryGetValue(def, out bool ok)) return ok;
            ok = false;
            if (def.thingClass != null)
            {
                if (typeof(Building_basin).IsAssignableFrom(def.thingClass)) ok = true;
                if (typeof(Building_shower).IsAssignableFrom(def.thingClass)) ok = true;
            }
            if (!ok && def.comps != null)
                for (int i = 0; i < def.comps.Count; i++)
                {
                    System.Type c = def.comps[i].compClass;
                    if (c != null && (typeof(CompWaterStorage).IsAssignableFrom(c) || typeof(CompBaseWell).IsAssignableFrom(c))) ok = true;
                }
            sourceDefs[def] = ok;
            return ok;
        }

                public static float AvailableLitres(Thing t, out ContaminationLevel quality)
        {
            quality = ContaminationLevel.Untreated;
            CompWaterStorage own = t.TryGetComp<CompWaterStorage>();
            if (own != null)
            {
                quality = own.WaterQuality;
                return own.WaterStorage;
            }
            CompPipe pipe = t.TryGetComp<CompPipe>();
            PlumbingNet net = pipe != null ? pipe.pipeNet : null;
            CompBaseWell well = t.TryGetComp<CompBaseWell>();
            if (well != null)
            {
                if (net != null && net.WaterStorage > 0.25f) { quality = NetQuality(net); return net.WaterStorage; }
                quality = well.PollutionPct > 1f ? ContaminationLevel.Contaminated : ContaminationLevel.Untreated;
                return float.MaxValue;
            }
            if (net == null) return 0f;
            quality = NetQuality(net);
            return net.WaterStorage;
        }

        private static ContaminationLevel NetQuality(PlumbingNet net)
        {
            ContaminationLevel q = ContaminationLevel.Treated;
            for (int i = 0; i < net.WaterTowers.Count; i++)
                if (net.WaterTowers[i].WaterStorage > 0f) q = DbhCompat.Worse(q, net.WaterTowers[i].WaterQuality);
            return q;
        }

                public static int DrawFromSource(Pawn pawn, Thing t, int units)
        {
            if (t == null || !t.Spawned || units < 1) return 0;
            int n = Mathf.Min(units, Mathf.FloorToInt(AvailableLitres(t, out ContaminationLevel quality) / WaterMath.KgPerUnit + 1e-4f));
            if (n < 1) return 0;
            float litres = n * WaterMath.KgPerUnit;
            CompWaterStorage own = t.TryGetComp<CompWaterStorage>();
            CompPipe pipe = t.TryGetComp<CompPipe>();
            bool byHand = t.TryGetComp<CompBaseWell>() != null && (pipe?.pipeNet == null || pipe.pipeNet.WaterStorage < litres);
            if (own != null) own.WaterStorage = Mathf.Max(0f, own.WaterStorage - litres);
            else if (!byHand)
            {
                if (pipe?.pipeNet == null || !pipe.pipeNet.PullWater(litres, out ContaminationLevel pulled)) return 0;
                quality = pulled;
            }
            DbhWaterQuality.lastDrawSource = t;
            DbhWaterQuality.lastDrawQuality = quality;
            return n;
        }

                public static Thing FindFetchSource(Pawn pawn, IntVec3 origin, float radius)
        {
            Map map = pawn.Map;
            if (map == null) return null;
            float maxSq = radius >= 999f ? float.MaxValue : radius * radius;
            Thing best = null;
            float bestSq = float.MaxValue;
            List<Building> buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (!IsSourceDef(b.def)) continue;
                float d = (b.Position - origin).LengthHorizontalSquared;
                if (d > maxSq || d >= bestSq) continue;
                if (!Usable(pawn, b, out _)) continue;
                best = b;
                bestSq = d;
            }
            return best;
        }

        public static bool Usable(Pawn pawn, Thing b, out string reason)
        {
            reason = null;
            if (b.IsForbidden(pawn) || b.IsBurning()) { reason = "ForbiddenLower".Translate(); return false; }
            if (AvailableLitres(b, out ContaminationLevel q) < WaterMath.KgPerUnit) { reason = "AO_DBH_SourceDry".Translate(); return false; }
            if (q == ContaminationLevel.Contaminated) { reason = "AO_DBH_SourceContaminated".Translate(); return false; }
            PathEndMode mode = b.def.hasInteractionCell ? PathEndMode.InteractionCell : PathEndMode.Touch;
            if (!pawn.CanReach(b, mode, Danger.Some)) { reason = "NoPath".Translate().CapitalizeFirst(); return false; }
            return true;
        }
    }

        public class FloatMenuOptionProvider_FetchFromBuilding : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Thing clickedThing, FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (pawn == null || water == null || clickedThing == null || !DbhFetching.IsSourceDef(clickedThing.def)) yield break;
            if (clickedThing.Faction != Faction.OfPlayer) yield break;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) yield break;
            int carry = pawn.carryTracker.MaxStackSpaceEver(water);
            float litres = DbhFetching.AvailableLitres(clickedThing, out _);
            int units = Mathf.Min(carry, litres >= float.MaxValue ? carry : Mathf.FloorToInt(litres / WaterMath.KgPerUnit + 1e-4f));
            if (!DbhFetching.Usable(pawn, clickedThing, out string reason) || units < 1)
            {
                yield return new FloatMenuOption("AO_FetchWaterOrder".Translate(0) + ": " + (reason ?? "AO_FetchCannotCarry".Translate().Resolve()), null);
                yield break;
            }
            Thing source = clickedThing;
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("AO_FetchWaterOrder".Translate(units), () =>
            {
                Job job = JobMaker.MakeJob(WaterFetchDefOf.AO_FetchWater, source.Position, source);
                job.count = units;
                job.playerForced = true;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }), pawn, clickedThing);
        }
    }
}
