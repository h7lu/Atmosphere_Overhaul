using System.Collections.Generic;
using System.Text;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Plants
{
    public static class PlantGasExchange
    {
        public const float GrossO2GramsPerDay = 92f;
        public const float RespirationShare = 0.35f;
        public const float DayWindowTicks = 0.55f * GenDate.TicksPerDay;
        public const float TranspirationKgPerDay = 5f;
        public const float DefaultMinPressureHpa = 250f;
        public const int DroughtDeathTicks = 450000;
        public const float NormalOxygenHpa = 212.8f;

        private static readonly Dictionary<ThingDef, float> coverCache = new Dictionary<ThingDef, float>();

        public static float Cover(ThingDef def)
        {
            if (coverCache.TryGetValue(def, out float c)) return c;
            PlantAtmosphereExtension ext = def.GetModExtension<PlantAtmosphereExtension>();
            if (ext != null && ext.leafArea >= 0f) c = ext.leafArea;
            else if (def.plant == null) c = 0f;
            else
            {
                bool crop = def.plant.Sowable && def.plant.Harvestable;
                c = def.plant.IsTree || crop ? 1f : Mathf.Clamp(0.3f + def.fillPercent, 0.3f, 1f);
                if (def.plant.cavePlant) c *= 0.5f;
            }
            coverCache[def] = c;
            return c;
        }

        public const float ReferenceGrowDays = 6f;

        public static float Thirst(ThingDef def)
        {
            if (thirstCache.TryGetValue(def, out float t)) return t;
            float speed = def.plant != null && def.plant.growDays > 0f ? ReferenceGrowDays / def.plant.growDays : 1f;
            float hunger = def.plant != null && !def.plant.completelyIgnoreFertility ? 0.5f + def.plant.fertilitySensitivity : 0.5f;
            t = Mathf.Clamp(speed * hunger, 0.1f, 4f) * WaterUse(def);
            thirstCache[def] = t;
            return t;
        }

        private static readonly Dictionary<ThingDef, float> thirstCache = new Dictionary<ThingDef, float>();

        public static bool Heterotroph(ThingDef def)
        {
            return def.plant != null && (def.plant.diesToLight || def.plant.growOptimalGlow <= 0f);
        }

        private static readonly Dictionary<ThingDef, float> waterUseCache = new Dictionary<ThingDef, float>();

        public static float WaterUse(ThingDef def)
        {
            if (waterUseCache.TryGetValue(def, out float w)) return w;
            PlantAtmosphereExtension ext = def.GetModExtension<PlantAtmosphereExtension>();
            if (ext != null && ext.waterUseFactor > 0f) w = ext.waterUseFactor;
            else
            {
                double sum = 0, weight = 0;
                List<BiomeDef> biomes = DefDatabase<BiomeDef>.AllDefsListForReading;
                for (int b = 0; b < biomes.Count; b++)
                {
                    float c = biomes[b].CommonalityOfPlant(def);
                    if (c <= 0f) continue;
                    sum += c * biomes[b].plantDensity;
                    weight += c;
                }
                w = weight > 0 ? Mathf.Clamp((float)(sum / weight) / 0.5f, 0.2f, 1f) : 1f;
            }
            waterUseCache[def] = w;
            return w;
        }

        public const float WildSupplyFloor = 0.75f;

        public static float ThirstScale => AtmosphereOverhaulMod.Settings != null ? AtmosphereOverhaulMod.Settings.plantThirstScale : 0f;

        public static float MinPressure(ThingDef def)
        {
            PlantAtmosphereExtension ext = def.GetModExtension<PlantAtmosphereExtension>();
            return ext != null && ext.minPressureHpa > 0f ? ext.minPressureHpa : DefaultMinPressureHpa;
        }

        public static float SaturationHpa(float celsius)
        {
            return 6.112f * Mathf.Exp(17.62f * celsius / (243.12f + celsius));
        }

        public static float PercentPerGram(float hpa) => 0.01504f * 1013.25f / Mathf.Max(50f, hpa);

        public static float PercentPerM3(float hpa) => 20f * 1013.25f / Mathf.Max(50f, hpa);

        public static float Metabolism(Pawn pawn)
        {
            Need_Food food = pawn.needs?.food;
            return food != null
                ? food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true) / Need_Food.BaseFoodFallPerTick
                : Mathf.Pow(Mathf.Max(0.05f, pawn.BodySize), 0.75f);
        }

        public static bool TryCellAir(Map map, AtmosphereMapComponent atm, int index, out float celsius, out float hpa,
            out float rh01, out float o2Percent)
        {
            celsius = 20f; hpa = 1013.25f; rh01 = 0.5f; o2Percent = 21f;
            if (atm == null || atm.Engine == null) return false;
            if (!atm.TryGetSample(index, out LocalAtmosphereSample s)) return false;
            celsius = s.Temperature;
            rh01 = Mathf.Clamp01(s.Moisture);
            o2Percent = s.OxygenPercent;
            hpa = Mathf.Max(0f, atm.Engine.AmbientSurfacePressurePa + atm.Engine.StoredPressureAt(index)) / 100f;
            return true;
        }

        public static bool IsNativeWild(Plant plant)
        {
            return !plant.sown && plant.Map?.Biome != null && plant.Map.Biome.AllWildPlants.Contains(plant.def);
        }

        public struct AirFactors
        {
            public float Vpd, Oxygen, Pressure, Soil;
            public float Product => Vpd * Oxygen * Pressure * Soil;
        }

        public const float BaseGrowthMultiplier = 1.5f;

        public static bool TryAirFactors(Plant plant, out AirFactors f)
        {
            f = new AirFactors { Vpd = 1f, Oxygen = 1f, Pressure = 1f, Soil = 1f };
            if (plant == null || !plant.Spawned) return false;
            Map map = plant.Map;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(map);
            if (soil == null || !soil.Active) return false;
            AtmosphereMapComponent atm = AtmosphereComponentCache.Get(map);
            int i = map.cellIndices.CellToIndex(plant.Position);
            if (!TryCellAir(map, atm, i, out float c, out float hpa, out float rh, out float o2)) return false;
            float use = WaterUse(plant.def);
            float vpd = Mathf.Max(0f, SaturationHpa(c) * (1f - rh)) / 10f;
            float tol = 1f / Mathf.Max(0.1f, use);
            f.Vpd = Mathf.Lerp(1f, 0.4f, Mathf.InverseLerp(2.5f * tol, 6f * tol, vpd));
            float pO2 = hpa * o2 / 100f;
            f.Oxygen = Mathf.Clamp(1f + 0.3f * (NormalOxygenHpa - pO2) / NormalOxygenHpa, 0.4f, 1.15f);
            float minP = MinPressure(plant.def);
            f.Pressure = Mathf.InverseLerp(minP, 2f * minP, hpa);
            f.Soil = soil.Supply(i);
            if (ThirstScale <= 0f) f.Soil = 1f;
            if (!plant.sown) f.Soil = Mathf.Max(f.Soil, WildSupplyFloor);
            return true;
        }

        public static void UpdatePlant(Plant plant)
        {
            if (plant == null || !plant.Spawned || plant.Destroyed) return;
            Map map = plant.Map;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(map);
            if (soil == null || !soil.Active || soil.dayO2PercentPerTick == null) return;
            int i = map.cellIndices.CellToIndex(plant.Position);
            CompPlantWater comp = plant.GetComp<CompPlantWater>();

            float cover = Cover(plant.def);
            float L = plant.Growth * cover;
            if (L <= 0f || plant.LeaflessNow)
            {
                soil.ClearPlantRates(i);
                return;
            }
            AtmosphereMapComponent atm = AtmosphereComponentCache.Get(map);
            if (!TryCellAir(map, atm, i, out float c, out float hpa, out float rh, out _)) { soil.ClearPlantRates(i); return; }
            float rate = plant.GrowthRate / BaseGrowthMultiplier;
            bool roofed = map.roofGrid.Roofed(i);
            float mix = roofed ? 1f : SoilWaterMapComponent.OutdoorMixingFactor;
            float pctPerGram = PercentPerGram(hpa);

            float q10 = Mathf.Pow(2f, (Mathf.Clamp(c, -10f, 45f) - 20f) / 10f);
            float maintenance = RespirationShare * GrossO2GramsPerDay / GenDate.TicksPerDay * L * q10;
            if (Heterotroph(plant.def))
            {
                soil.dayO2PercentPerTick[i] = 0f;
                float growth = (1f - RespirationShare) * GrossO2GramsPerDay / GenDate.TicksPerDay * L * rate;
                soil.respO2PercentPerTick[i] = -(maintenance + growth) * pctPerGram * mix;
            }
            else
            {
                soil.dayO2PercentPerTick[i] = GrossO2GramsPerDay / DayWindowTicks * L * rate * pctPerGram * mix;
                soil.respO2PercentPerTick[i] = -maintenance * pctPerGram * mix;
            }

            float es = SaturationHpa(c);
            float deficitHpa = Mathf.Max(0f, es * (1f - rh));
            float hpaPerKg = WaterMath.HpaCellPerKg(c);
            float kgPerTick = TranspirationKgPerDay / DayWindowTicks * Thirst(plant.def) * (plant.sown ? ThirstScale : 1f) * L * rate
                * (deficitHpa / 10f) * Mathf.Sqrt(1013.25f / Mathf.Max(50f, hpa));
            float capKgPerTick = deficitHpa / Mathf.Max(1f, hpaPerKg) / 2000f;
            if (roofed && kgPerTick > capKgPerTick) kgPerTick = capKgPerTick;
            soil.dayWaterKgPerTick[i] = kgPerTick;
            soil.vaporHpaPerKg[i] = hpaPerKg * mix;

            if (comp != null)
            {
                bool dry = ThirstScale > 0f && plant.sown && soil.CapacityMm(i) > 0f && soil.Supply(i) <= 0.001f;
                comp.dryTicks = dry ? comp.dryTicks + 2000 : 0;
            }
        }

        public static bool DyingOfDrought(Plant plant)
        {
            CompPlantWater comp = plant.GetComp<CompPlantWater>();
            if (comp == null || comp.dryTicks <= 0 || ThirstScale <= 0f) return false;
            return comp.dryTicks > DroughtDeathTicks / Mathf.Max(0.1f, WaterUse(plant.def));
        }
    }

    public class CompProperties_PlantWater : CompProperties
    {
        public CompProperties_PlantWater() { compClass = typeof(CompPlantWater); }
    }

    public class CompPlantWater : ThingComp
    {
        public int dryTicks;

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref dryTicks, "aoDryTicks", 0);
        }
    }

    [StaticConstructorOnStartup]
    public static class PlantWaterDefInjector
    {
        static PlantWaterDefInjector()
        {
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def.plant == null || def.thingClass == null || !typeof(Plant).IsAssignableFrom(def.thingClass)) continue;
                if (def.HasComp(typeof(CompPlantWater))) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                def.comps.Add(new CompProperties_PlantWater());
            }
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using AtmosphereOverhaul.Plants;

    [HarmonyPatch(typeof(Plant), nameof(Plant.GrowthRate), MethodType.Getter)]
    internal static class Plant_GrowthRate_AirPatch
    {
        public static void Postfix(Plant __instance, ref float __result)
        {
            if (__result <= 0f) return;
            if (PlantGasExchange.TryAirFactors(__instance, out PlantGasExchange.AirFactors f)) __result *= f.Product * PlantGasExchange.BaseGrowthMultiplier;
        }
    }

    [HarmonyPatch(typeof(Plant), nameof(Plant.GrowthRateCalcDesc), MethodType.Getter)]
    internal static class Plant_GrowthRateCalcDesc_AirPatch
    {
        public static void Postfix(Plant __instance, ref string __result)
        {
            if (!PlantGasExchange.TryAirFactors(__instance, out PlantGasExchange.AirFactors f)) return;
            var sb = new StringBuilder(__result ?? "");
            Add(sb, "AO_PlantFactor_Base", PlantGasExchange.BaseGrowthMultiplier);
            Add(sb, "AO_PlantFactor_DryAir", f.Vpd);
            Add(sb, "AO_PlantFactor_Oxygen", f.Oxygen);
            Add(sb, "AO_PlantFactor_Pressure", f.Pressure);
            Add(sb, "AO_PlantFactor_SoilWater", f.Soil);
            __result = sb.ToString();
        }

        private static void Add(StringBuilder sb, string key, float v)
        {
            if (Mathf.Abs(v - 1f) < 0.005f) return;
            sb.AppendInNewLine("StatsReport_MultiplierFor".Translate(key.Translate()) + ": " + v.ToStringPercent());
        }
    }

    [HarmonyPatch(typeof(Plant), nameof(Plant.TickLong))]
    internal static class Plant_TickLong_GasPatch
    {
        public static void Postfix(Plant __instance)
        {
            PlantGasExchange.UpdatePlant(__instance);
        }
    }

    [HarmonyPatch(typeof(Plant), nameof(Plant.GrowthRateFactor_Drought), MethodType.Getter)]
    internal static class Plant_DroughtFactor_SoilPatch
    {
        public static void Postfix(Plant __instance, ref float __result)
        {
            if (__result >= 1f || !__instance.Spawned) return;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(__instance.Map);
            if (soil != null && soil.Active) __result = 1f;
        }
    }

    [HarmonyPatch(typeof(Blight), "ReproduceMTBHours", MethodType.Getter)]
    internal static class Blight_Humidity_Patch
    {
        public static void Postfix(Blight __instance, ref float __result)
        {
            if (__result <= 0f || !__instance.Spawned) return;
            if (!AtmosphereInterface.TryGetRelativeHumidity(__instance.Map, __instance.Position, out float rh)) return;
            float w = Mathf.Clamp01((rh - 0.9f) / 0.1f);
            if (w > 0f) __result /= 1f + 2f * w;
        }
    }

    [HarmonyPatch(typeof(Plant), nameof(Plant.GetInspectString))]
    internal static class Plant_InspectString_SoilPatch
    {
        public static void Postfix(Plant __instance, ref string __result)
        {
            if (!__instance.Spawned) return;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(__instance.Map);
            if (soil == null || !soil.Active) return;
            int i = __instance.Map.cellIndices.CellToIndex(__instance.Position);
            float cap = soil.CapacityMm(i);
            if (cap <= 0f) return;
            string line = "AO_SoilWaterInspect".Translate(soil.HeldMm(i).ToString("0"), cap.ToString("0"));
            __result = __result.NullOrEmpty() ? line : __result + "\n" + line;
        }
    }

    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.SetTerrain))]
    internal static class TerrainGrid_SetTerrain_SoilPatch
    {
        public static void Postfix(IntVec3 c, Map ___map)
        {
            SoilWaterMapComponent.For(___map)?.Notify_TerrainChanged(c);
        }
    }
}
