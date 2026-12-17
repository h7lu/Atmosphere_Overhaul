using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using PipeSystem;
using RimWorld;
using UnityEngine;
using VanillaGravshipExpanded;
using Verse;

namespace AtmosphereOverhaul.VGE
{
        [StaticConstructorOnStartup]
    public static class VgeCompatStartup
    {
        static VgeCompatStartup()
        {
            Harmony harmony = new Harmony("h7lu.AtmosphereOverhaul.VGE");
            harmony.Patch(AccessTools.Method(typeof(CompResourceTrader_OxygenPusher), nameof(CompResourceTrader_OxygenPusher.CompTickRare)),
                prefix: new HarmonyMethod(typeof(OxygenPusherBridge), nameof(OxygenPusherBridge.Prefix)));
            VacuumEnvironment.AmbientOverride = SolarFlareAmbient;
            Log.Message("[AtmosphereOverhaul] Vanilla Gravship Expanded compatibility active: oxygen pusher bridge, solar flare ambient.");
        }

        private static float? SolarFlareAmbient(Map map)
        {
            if (map == null || VGEDefOf.VGE_SpaceSolarFlare == null || map.gameConditionManager == null) return null;
            return map.gameConditionManager.ConditionIsActive(VGEDefOf.VGE_SpaceSolarFlare) ? 120f : (float?)null;
        }
    }

        public static class OxygenPusherBridge
    {
        private const float TargetPa = 95000f;
        private const float StandardPa = 101325f;
        private const float M3PerUnit = 5f;
        private const float CellColumnMetres = 5f;
        private const int MaxSamples = 100;

        public static bool Prefix(CompResourceTrader_OxygenPusher __instance)
        {
            Map map = __instance.parent.Map;
            if (map == null || !map.Biome.inVacuum) return true;
            AtmosphereMapComponent atmosphere = AtmosphereComponentCache.Get(map);
            if (atmosphere == null || atmosphere.Engine == null) return true;
            Run(__instance, map);
            return false;
        }

        private static void Run(CompResourceTrader_OxygenPusher comp, Map map)
        {
            ThingWithComps parent = comp.parent;
            CompProperties_ResourceTrader_OxygenPusher props = parent.def.GetCompProperties<CompProperties_ResourceTrader_OxygenPusher>();
            if (props == null) return;
            if (props.requiresPower && comp.PowerTrader != null && comp.PowerTrader.Off) return;
            PipeNet net = comp.PipeNet;
            if (net == null || !comp.ResourceOn) { comp.LowPowerMode = true; return; }
            float available = net.TotalProductionThisTick + net.Stored - net.TotalConsumptionThisTick;
            if (available <= 0f) { comp.LowPowerMode = true; return; }

            IntVec3 cell = parent.Position + props.oxygenCellOffset.RotatedBy(parent.Rotation);
            Room room = cell.GetRoom(map);
            if (room == null || room.ExposedToSpace) { comp.LowPowerMode = true; return; }

            int count = room.CellCount;
            if (count <= 0) { comp.LowPowerMode = true; return; }
            int step = Mathf.Max(1, count / MaxSamples);
            double sum = 0; int n = 0, k = 0;
            foreach (IntVec3 c in room.Cells)
            {
                if (k++ % step != 0) continue;
                float pa;
                if (AtmosphereInterface.TryGetPressurePascals(map, c, out pa)) { sum += pa; n++; }
            }
            if (n == 0) { comp.LowPowerMode = true; return; }
            float meanPa = (float)(sum / n);
            float neededM3 = (TargetPa - meanPa) / StandardPa * count * CellColumnMetres;
            if (neededM3 <= 0.01f) { comp.LowPowerMode = true; return; }
            comp.LowPowerMode = false;

            float unitsFull = ((CompProperties_ResourceTrader)props).consumptionPerTick * 249.99998f;
            if (unitsFull <= 0f) return;
            float units = Mathf.Min(unitsFull, available);
            float m3 = units * M3PerUnit;
            if (m3 > neededM3) { units *= neededM3 / m3; m3 = neededM3; }
            if (m3 <= 0f) return;

            float kPa = Mathf.Max(1f, meanPa / 1000f);
            float cellVolumes = m3 * (StandardPa / 1000f) / kPa / CellColumnMetres;
            float celsius;
            if (!AtmosphereInterface.TryGetTemperature(map, cell, out celsius)) celsius = 20f;
            AtmosphereInterface.AddVolumeSourceAtTemperature(map, cell, cellVolumes, 21f, Mathf.Clamp(celsius, 15f, 25f));
            net.ExtraConsumptionThisTick += units;
        }
    }
}
