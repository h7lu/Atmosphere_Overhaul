using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.Plants;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public sealed class CompProperties_MoisturePumpWater : CompProperties
    {
        public float soilFloorFraction = 0.5f;
        public float drainDays = 1f;
        public int overflowUnits = 75;
        public CompProperties_MoisturePumpWater() { compClass = typeof(CompMoisturePumpWater); }
    }

    public sealed class CompMoisturePumpWater : ThingComp
    {
        public float pendingUnits;
        private int droppedUnits;

        private static readonly Func<CompTerrainPump, float> CurrentRadiusGetter = MakeGetter<float>("CurrentRadius");
        private static readonly Func<CompTerrainPump, bool> WorkingGetter = MakeGetter<bool>("Working");

        public CompProperties_MoisturePumpWater Props => (CompProperties_MoisturePumpWater)props;

        private static Func<CompTerrainPump, T> MakeGetter<T>(string name)
        {
            var getter = AccessTools.PropertyGetter(typeof(CompTerrainPump), name);
            if (getter == null) { Log.Warning("[AtmosphereOverhaul] CompTerrainPump." + name + " not found; moisture pump water disabled."); return null; }
            return AccessTools.MethodDelegate<Func<CompTerrainPump, T>>(getter);
        }

                public float Radius
        {
            get
            {
                CompTerrainPump pump = parent.GetComp<CompTerrainPump>();
                if (pump == null || CurrentRadiusGetter == null || WorkingGetter == null || !WorkingGetter(pump)) return 0f;
                return CurrentRadiusGetter(pump);
            }
        }

        public void Credit(float mm)
        {
            if (mm > 0f) pendingUnits += mm / WorkGiver_WaterPlants.MmPerUnit;
        }

        public override void CompTickRare()
        {
            base.CompTickRare();
            if (!parent.Spawned) return;
            SoilWaterMapComponent.For(parent.Map)?.RegisterPump(this);
            SetOut();
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            SoilWaterMapComponent.For(map)?.UnregisterPump(this);
        }

        private void SetOut()
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (HydrationHooks.PipeWaterOut != null && pendingUnits > 0f)
            {

                float kg = pendingUnits * WaterMath.KgPerUnit;
                float left = HydrationHooks.PipeWaterOut(parent, kg);
                droppedUnits += Mathf.RoundToInt((kg - left) / WaterMath.KgPerUnit);
                pendingUnits = left / WaterMath.KgPerUnit;
            }
            int units = Mathf.FloorToInt(pendingUnits + 1e-4f);
            if (water == null || units < 1) return;
            int lying = 0;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(parent.Position, 2f, true))
            {
                if (!c.InBounds(parent.Map)) continue;
                List<Thing> things = parent.Map.thingGrid.ThingsListAtFast(c);
                for (int i = 0; i < things.Count; i++) if (things[i].def == water) lying += things[i].stackCount;
            }
            if (lying >= Props.overflowUnits) { pendingUnits = Mathf.Min(pendingUnits, 1f); return; }
            Thing stack = ThingMaker.MakeThing(water);
            stack.stackCount = Mathf.Min(units, water.stackLimit, Props.overflowUnits - lying);
            int placing = stack.stackCount;
            HydrationHooks.WaterMade?.Invoke(stack, parent.Map, parent.Position, parent);
            if (!GenPlace.TryPlaceThing(stack, parent.Position, parent.Map, ThingPlaceMode.Near)) { if (!stack.Destroyed) stack.Destroy(); return; }
            pendingUnits -= placing;
            droppedUnits += placing;
        }

        public override string CompInspectStringExtra()
        {
            return "AO_MoisturePumpWater".Translate(droppedUnits, pendingUnits.ToString("0.0"));
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref pendingUnits, "aoPendingUnits", 0f);
            Scribe_Values.Look(ref droppedUnits, "aoDroppedUnits", 0);
        }

                public static float DrainedWaterMm(TerrainDef t)
        {
            if (t == null) return 0f;
            AtmosphereTerrainExtension ext = t.GetModExtension<AtmosphereTerrainExtension>();
            if (ext != null && ext.drainedWaterMm >= 0f) return ext.drainedWaterMm;
            if (t.IsWater) return 300f;
            if (t.defName.Contains("Marsh")) return 150f;
            if (t.defName.Contains("Mud")) return 100f;
            return 0f;
        }
    }

    [HarmonyPatch(typeof(CompTerrainPumpDry), "AffectCell", new[] { typeof(IntVec3) })]
    internal static class CompTerrainPumpDry_AffectCell_WaterPatch
    {
        public static void Prefix(CompTerrainPumpDry __instance, IntVec3 c, out TerrainDef __state)
        {
            Map map = __instance.parent.Map;
            __state = map != null && c.InBounds(map) ? c.GetTerrain(map) : null;
        }

        public static void Postfix(CompTerrainPumpDry __instance, IntVec3 c, TerrainDef __state)
        {
            Map map = __instance.parent.Map;
            if (__state == null || map == null || !c.InBounds(map) || c.GetTerrain(map) == __state) return;
            __instance.parent.GetComp<CompMoisturePumpWater>()?.Credit(CompMoisturePumpWater.DrainedWaterMm(__state));
        }
    }
}
