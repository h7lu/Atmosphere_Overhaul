using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public sealed class CompProperties_HeatedFloorMat : CompProperties
    {
        public float idleWatts = 5f;
        public float airKelvinPerTickPerCell = 0.003f;
        public const int IntervalTicks = 30;
        public CompProperties_HeatedFloorMat() { compClass = typeof(CompHeatedFloorMat); }
    }

    public sealed class CompHeatedFloorMat : ThingComp
    {
        private const float HeatingMarginKelvin = 0.05f;

        private float meanGround = float.NaN;
        private bool heating;

        private CompProperties_HeatedFloorMat Props => (CompProperties_HeatedFloorMat)props;

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(CompProperties_HeatedFloorMat.IntervalTicks)) return;
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            CompTempControl control = parent.GetComp<CompTempControl>();
            Map map = parent.Map;
            bool on = power != null && power.PowerOn && control != null;
            float target = control != null ? control.targetTemperature : 0f;
            float sum = 0f;
            int count = 0;
            bool anyBelow = false;
            float airStep = Props.airKelvinPerTickPerCell * CompProperties_HeatedFloorMat.IntervalTicks;
            foreach (IntVec3 cell in parent.OccupiedRect())
            {
                if (!AtmosphereInterface.TryGetGroundTemperature(map, cell, out float ground)) continue;
                sum += ground;
                count++;
                float gap = target - ground;
                if (!on || gap <= HeatingMarginKelvin) continue;
                anyBelow = true;
                AtmosphereInterface.AddGroundTemperatureDelta(map, cell, gap);
            }
            if (on)
            {
                foreach (IntVec3 cell in parent.OccupiedRect())
                {
                    if (!AtmosphereInterface.TryGetTemperature(map, cell, out float air)) continue;
                    float airGap = target - air;
                    if (airGap <= HeatingMarginKelvin) continue;
                    anyBelow = true;
                    AtmosphereInterface.AddTemperatureDelta(map, cell, Mathf.Min(airStep, airGap));
                }
            }
            meanGround = count > 0 ? sum / count : float.NaN;
            heating = anyBelow;
            if (power != null)
            {
                float running = power.Props.PowerConsumption;
                power.PowerOutput = -(heating ? running : Mathf.Min(running, Props.idleWatts));
            }
        }

        public override string CompInspectStringExtra()
        {
            if (float.IsNaN(meanGround)) return null;
            return "AO_HeatedMat_Floor".Translate(meanGround.ToString("F1"));
        }
    }

    public class PlaceWorker_NoOverlappingMat : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            foreach (IntVec3 cell in GenAdj.OccupiedRect(loc, rot, checkingDef.Size))
            {
                if (!cell.InBounds(map)) continue;
                var things = cell.GetThingList(map);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing other = things[i];
                    if (other == thingToIgnore || other == thing) continue;
                    ThingDef def = other.def;
                    if (def.category != ThingCategory.Building && !def.IsBlueprint && !def.IsFrame) continue;
                    if (GenConstruct.BuiltDefOf(def) is ThingDef built && built.HasComp(typeof(CompHeatedFloorMat)))
                        return "SpaceAlreadyOccupied".Translate();
                }
            }
            return true;
        }
    }

    public class PlaceWorker_MatTerrain : PlaceWorker
    {
        private static TerrainAffordanceDef shallowWater;
        private static bool resolved;

        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            if (!resolved)
            {
                resolved = true;
                shallowWater = DefDatabase<TerrainAffordanceDef>.GetNamedSilentFail("ShallowWater");
            }
            foreach (IntVec3 cell in GenAdj.OccupiedRect(loc, rot, checkingDef.Size))
            {
                if (!cell.InBounds(map)) continue;
                var affordances = cell.GetAffordances(map);
                if (affordances.Contains(TerrainAffordanceDefOf.Light) || (shallowWater != null && affordances.Contains(shallowWater))) continue;
                return "TerrainCannotSupport".Translate(checkingDef).CapitalizeFirst();
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.CanPlaceBlueprintOver))]
    internal static class GenConstruct_CanPlaceBlueprintOver_Mat
    {
        private static bool IsMat(BuildableDef def) { return def is ThingDef t && t.HasComp(typeof(CompHeatedFloorMat)); }

        private static bool IsWallOrDoor(BuildableDef def)
        {
            ThingDef t = def as ThingDef;
            if (t == null || t.category != ThingCategory.Building) return false;
            return t.IsDoor || (t.passability == Traversability.Impassable && t.Fillage == FillCategory.Full);
        }

        public static void Postfix(BuildableDef newDef, ThingDef oldDef, ref bool __result)
        {
            if (!__result || oldDef == null) return;
            BuildableDef old = GenConstruct.BuiltDefOf(oldDef);
            if ((IsMat(newDef) && (IsWallOrDoor(old) || IsMat(old))) || (IsMat(old) && IsWallOrDoor(newDef)))
                __result = false;
        }
    }
}
