using System.Collections.Generic;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{

    internal static class WaterMath
    {
        public const float KgPerUnit = 0.25f;

        public static float HpaCellPerKg(float celsius)
        {
            return 461.5f * Mathf.Max(1f, celsius + 273.15f) / (100f * GasTankMath.CellColumnMetres);
        }

        public static void RefreshCells(Thing parent, List<IntVec3> cells)
        {
            cells.Clear();
            Map map = parent.Map;
            cells.Add(parent.Position);
            foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(parent))
                if (c.InBounds(map) && !c.Impassable(map)) cells.Add(c);
        }

        public static float MeanRelativeHumidity(Map map, List<IntVec3> cells)
        {
            float sum = 0f; int n = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                float rh;
                if (AtmosphereInterface.TryGetRelativeHumidity(map, cells[i], out rh)) { sum += rh; n++; }
            }
            return n > 0 ? sum / n : -1f;
        }

        public static bool EmitWater(Thing parent, ref float poolKg)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) return true;
            if (HydrationHooks.PipeWaterOut != null && poolKg > 0f) poolKg = HydrationHooks.PipeWaterOut(parent, poolKg);
            for (int guard = 0; guard < 8 && poolKg >= KgPerUnit; guard++)
            {
                Thing unit = ThingMaker.MakeThing(water);
                HydrationHooks.WaterMade?.Invoke(unit, parent.Map, parent.Position, parent);
                HydrationHooks.CondensateMade?.Invoke(unit);
                if (!GenPlace.TryPlaceThing(unit, parent.Position, parent.Map, ThingPlaceMode.Near))
                {
                    if (!unit.Destroyed) unit.Destroy();
                    return false;
                }
                poolKg -= KgPerUnit;
            }
            return true;
        }
    }

    [DefOf]
    public static class AO_WaterDefOf
    {
        public static ThingDef AO_Water;
        static AO_WaterDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(AO_WaterDefOf)); }
    }

    public sealed class CompProperties_Humidifier : CompProperties
    {
        public float maxKgPerHour = 1f;
        public float runningWatts = 60f;
        public float idleWatts = 5f;
        public CompProperties_Humidifier() { compClass = typeof(CompHumidifier); }
    }

    public sealed class CompHumidifier : ThingComp
    {
        public float goalPercent = 50f;
        public bool IsRunning { get; private set; }
        private float lastRh = -1f;
        private string status;
        private readonly List<IntVec3> cells = new List<IntVec3>();
        private int cellsTick = -100000;
        private CompProperties_Humidifier Props { get { return (CompProperties_Humidifier)props; } }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref goalPercent, "goalPercent", 50f);
        }

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(60)) return;
            Map map = parent.Map;
            if (cells.Count == 0 || Find.TickManager.TicksGame - cellsTick >= 250)
            { WaterMath.RefreshCells(parent, cells); cellsTick = Find.TickManager.TicksGame; }
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            CompRefuelable water = parent.GetComp<CompRefuelable>();
            lastRh = WaterMath.MeanRelativeHumidity(map, cells);
            bool running = true;
            if (power != null && !power.PowerOn) { status = "AO_HumidityNoPower".Translate(); running = false; }
            else if (water == null || water.Fuel <= 0f) { status = "AO_HumidifierNoWater".Translate(); running = false; }
            else if (lastRh < 0f || lastRh * 100f >= goalPercent) { status = "AO_HumidityGoalReached".Translate((Mathf.Max(0f, lastRh) * 100f).ToString("0"), goalPercent.ToString("0")); running = false; }
            IsRunning = running;
            if (power != null) power.PowerOutput = -(running ? Props.runningWatts : Props.idleWatts);
            if (!running) return;
            status = null;
            float kg = Mathf.Min(Mathf.Max(0f, Props.maxKgPerHour) * 60f / GasTankMath.TicksPerHour, water.Fuel * WaterMath.KgPerUnit);
            if (kg <= 0f) return;
            float perCell = kg / cells.Count;
            for (int i = 0; i < cells.Count; i++)
            {
                float celsius;
                if (!AtmosphereInterface.TryGetTemperature(map, cells[i], out celsius)) celsius = parent.AmbientTemperature;
                AtmosphereInterface.AddMistDelta(map, cells[i], perCell * WaterMath.HpaCellPerKg(celsius));
            }
            water.ConsumeFuel(kg / WaterMath.KgPerUnit);
        }

        public override string CompInspectStringExtra()
        {
            if (status != null) return status;
            return "AO_HumidifierRunning".Translate((Props.maxKgPerHour / WaterMath.KgPerUnit).ToString("0.#"),
                (Mathf.Max(0f, lastRh) * 100f).ToString("0"), goalPercent.ToString("0"));
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            foreach (Gizmo g in GoalStepGizmos.Humidity(parent, () => goalPercent, v => goalPercent = v, "AO_HumidifierGoalTip"))
                yield return g;
        }
    }

    public sealed class CompProperties_Dehumidifier : CompProperties
    {
        public float sweptCellVolumesPerInterval = 1f;
        public float runningWatts = 300f;
        public float idleWatts = 10f;
        public CompProperties_Dehumidifier() { compClass = typeof(CompDehumidifier); }
    }

    public sealed class CompDehumidifier : ThingComp
    {
        public float goalPercent = 40f;
        private float waterPoolKg;
        private float lastRh = -1f, lastKgPerHour;
        private string status;
        private readonly List<IntVec3> cells = new List<IntVec3>();
        private int cellsTick = -100000;
        private CompProperties_Dehumidifier Props { get { return (CompProperties_Dehumidifier)props; } }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref goalPercent, "goalPercent", 40f);
            Scribe_Values.Look(ref waterPoolKg, "waterPoolKg");
        }

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(60)) return;
            Map map = parent.Map;
            if (cells.Count == 0 || Find.TickManager.TicksGame - cellsTick >= 250)
            { WaterMath.RefreshCells(parent, cells); cellsTick = Find.TickManager.TicksGame; }
            bool outputFull = !WaterMath.EmitWater(parent, ref waterPoolKg);
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            lastRh = WaterMath.MeanRelativeHumidity(map, cells);
            bool running = true;
            if (power != null && !power.PowerOn) { status = "AO_HumidityNoPower".Translate(); running = false; }
            else if (lastRh < 0f || lastRh * 100f <= goalPercent) { status = "AO_HumidityGoalReached".Translate((Mathf.Max(0f, lastRh) * 100f).ToString("0"), goalPercent.ToString("0")); running = false; }
            if (power != null) power.PowerOutput = -(running ? Props.runningWatts : Props.idleWatts);
            CompHeatPusher heat = parent.GetComp<CompHeatPusher>();
            if (heat != null) heat.enabled = running;
            if (!running) { lastKgPerHour = 0f; return; }
            AtmosphereMapComponent atmosphere = map.GetComponent<AtmosphereMapComponent>();
            LocalAtmosphereSettings settings = atmosphere != null ? atmosphere.Settings : null;
            float latent = settings != null ? settings.LatentHeatPerUnit : 2.5f;
            float share = Mathf.Min(1f, Mathf.Max(0f, Props.sweptCellVolumesPerInterval) / cells.Count);
            float goal = Mathf.Clamp01(goalPercent / 100f);
            float kg = 0f;
            for (int i = 0; i < cells.Count; i++)
            {
                float celsius, vapor;
                if (!AtmosphereInterface.TryGetTemperature(map, cells[i], out celsius)) continue;
                if (!AtmosphereInterface.TryGetAbsoluteVapor(map, cells[i], out vapor)) continue;
                float target = goal * AtmosphereThermodynamicKernel.VaporCapacity(celsius, settings);
                float removed = Mathf.Max(0f, vapor - target) * share;
                if (removed <= 0f) continue;
                AtmosphereInterface.AddMoistureDelta(map, cells[i], -removed);
                AtmosphereInterface.AddTemperatureDelta(map, cells[i], removed * latent);
                kg += removed / WaterMath.HpaCellPerKg(celsius);
            }
            waterPoolKg += kg;
            lastKgPerHour = kg * GasTankMath.TicksPerHour / 60f;
            status = outputFull ? "AO_DehumidifierOutputFull".Translate().ToString() : null;
        }

        public override string CompInspectStringExtra()
        {
            string pool = "AO_DehumidifierPool".Translate((waterPoolKg / WaterMath.KgPerUnit).ToStringPercent("0"));
            string line = "AO_DehumidifierRunning".Translate((lastKgPerHour / WaterMath.KgPerUnit).ToString("0.#"),
                (Mathf.Max(0f, lastRh) * 100f).ToString("0"), goalPercent.ToString("0"));
            if (status != null) line = status;
            return line + "\n" + pool;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            foreach (Gizmo g in GoalStepGizmos.Humidity(parent, () => goalPercent, v => goalPercent = v, "AO_DehumidifierGoalTip"))
                yield return g;
        }
    }

    public sealed class RotHumidityExtension : DefModExtension
    {
        public float rotFactorDry = 0.6f;
        public float rotFactorWet = 1.4f;
    }

    [HarmonyPatch(typeof(CompRottable), "TickInterval", new[] { typeof(int) })]
    public static class CompRottableHumidityPatch
    {
        private static readonly AccessTools.FieldRef<CompRottable, float> RotProgressField =
            AccessTools.FieldRefAccess<CompRottable, float>("rotProgressInt");

        internal static float Factor(ThingWithComps parent, out float rh)
        {
            rh = -1f;
            if (parent == null || !parent.Spawned) return 1f;
            Map map = parent.Map;
            IntVec3 cell = parent.Position;
            if (!AtmosphereInterface.TryGetRelativeHumidity(map, cell, out rh)) { rh = -1f; return 1f; }
            RotHumidityExtension ext = parent.def.GetModExtension<RotHumidityExtension>();
            if (ext != null) return Mathf.Lerp(ext.rotFactorDry, ext.rotFactorWet, Mathf.Clamp01(rh));
            return 0.6f + 0.8f * Mathf.Clamp01(rh);
        }

        public static void Prefix(CompRottable __instance, int delta)
        {
            if (delta <= 0) return;
            float rh;
            float factor = Factor(__instance.parent, out rh);
            if (factor == 1f) return;
            float rate = GenTemperature.RotRateAtTemperature(__instance.parent.AmbientTemperature);
            if (rate <= 0f) return;
            ref float progress = ref RotProgressField(__instance);
            progress = Mathf.Max(0f, progress + (factor - 1f) * rate * delta);
        }
    }

    [HarmonyPatch(typeof(CompRottable), "get_TicksUntilRotAtCurrentTemp")]
    public static class CompRottableTicksUntilRotHumidityPatch
    {
        public static void Postfix(CompRottable __instance, ref int __result)
        {
            if (__result <= 0 || __result >= 72000000) return;
            float rh;
            float factor = CompRottableHumidityPatch.Factor(__instance.parent, out rh);
            if (factor != 1f) __result = Mathf.RoundToInt(__result / factor);
        }
    }

    [HarmonyPatch(typeof(CompRottable), nameof(CompRottable.CompInspectStringExtra))]
    public static class CompRottableInspectHumidityPatch
    {
        public static void Postfix(CompRottable __instance, ref string __result)
        {
            if (__result.NullOrEmpty()) return;
            float rh;
            float factor = CompRottableHumidityPatch.Factor(__instance.parent, out rh);
            if (rh < 0f || Mathf.Abs(factor - 1f) < 0.02f) return;
            if (GenTemperature.RotRateAtTemperature(__instance.parent.AmbientTemperature) <= 0f) return;
            __result += "\n" + (factor > 1f ? "AO_RotHumid" : "AO_RotDry").Translate(
                (rh * 100f).ToString("0"), factor.ToStringPercent("0"));
        }
    }

    public sealed class ThoughtWorker_HumidAir : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            float rh;
            if (!Humidity(p, out rh)) return ThoughtState.Inactive;
            return rh > 0.75f && p.AmbientTemperature > 24f ? ThoughtState.ActiveAtStage(0) : ThoughtState.Inactive;
        }

        internal static bool Humidity(Pawn p, out float rh)
        {
            rh = 0f;
            if (p == null || !p.Spawned) return false;
            return AtmosphereInterface.TryGetRelativeHumidity(p.Map, p.Position, out rh);
        }
    }

    public sealed class ThoughtWorker_DryAir : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            float rh;
            if (!ThoughtWorker_HumidAir.Humidity(p, out rh)) return ThoughtState.Inactive;
            return rh < 0.15f ? ThoughtState.ActiveAtStage(0) : ThoughtState.Inactive;
        }
    }
}
