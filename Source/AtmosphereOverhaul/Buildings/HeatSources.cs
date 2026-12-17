using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public sealed class CompProperties_HeatSourceAtmosphere : CompProperties
    {
        public CompProperties_HeatSourceAtmosphere() { compClass = typeof(CompHeatSourceAtmosphere); }
    }

    public sealed class CompHeatSourceAtmosphere : ThingComp
    {
        public const float DefaultHeatFactor = 3f;
        private const int Interval = 60;
        private const float FireHeatPerSecondAtSizeOne = 64f;
        private static readonly HashSet<string> NoBurn = new HashSet<string> { "AtmosphericHeater", "BioferriteGenerator", "SunLamp" };

        private static readonly Func<CompHeatPusher, bool> ShouldPush = (Func<CompHeatPusher, bool>)Delegate.CreateDelegate(
            typeof(Func<CompHeatPusher, bool>), null, AccessTools.PropertyGetter(typeof(CompHeatPusher), "ShouldPushHeatNow"));

        private readonly SourceSlots slots = new SourceSlots("AO.HeatSource.");
        private float lastFactor = 1f;
        private bool lastOn;

                public bool Burns
        {
            get
            {
                int setting = AO_FacilityExtension.For(parent.def).burnsOxygen;
                if (setting >= 0) return setting > 0;
                return parent.GetComp<CompRefuelable>() != null && !NoBurn.Contains(parent.def.defName);
            }
        }

                public bool Replaces => parent.Spawned && FacilityMath.Atmosphere(parent) != null;

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(Interval)) return;
            if (FacilityMath.Atmosphere(parent) == null) return;
            CompHeatPusher pusher = parent.GetComp<CompHeatPusher>();
            if (pusher == null) return;
            Map map = parent.Map;
            IntVec3 cell = parent.Position;
            bool on = ShouldPush(pusher);
            bool burns = Burns && pusher.Props.heatPerSecond > 0f;
            AO_FacilityExtension ext = AO_FacilityExtension.For(parent.def);
            float heatPerSecond = pusher.Props.heatPerSecond;
            float g = 1f;
            if (burns) g = Mathf.Clamp(FireOxygen.Factor(map, cell, out _), 0f, FireBehaviorTuning.OxygenMaxFactor);
            float sizeEquivalent = ext.fireSize > 0f ? ext.fireSize : heatPerSecond / FireHeatPerSecondAtSizeOne;
            float perTick = ext.fireSize > 0f
                ? 160f * ext.fireSize * FireBehaviorTuning.AirHeatMultiplier / 150f
                : heatPerSecond * (ext.pusherHeatFactor > 0f ? ext.pusherHeatFactor : DefaultHeatFactor) / FacilityMath.TicksPerSecond;
            float t = FacilityMath.Celsius(map, cell, parent);
            float efficiency = heatPerSecond < 0f
                ? Mathf.Clamp01((t + 273.15f) / 150f)
                : (t <= 200f ? 1f : Mathf.Clamp01((300f - t) / 100f));
            bool running = on && g > 0f;
            lastOn = running;
            lastFactor = g;
            slots.Set(parent, 0, cell, new AtmosphereSourceRates
            {
                TemperaturePerTick = running ? perTick * g * efficiency : 0f,
                OxygenPercentPerTick = running && burns ? -FireBehaviorTuning.OxygenUsePerSize * sizeEquivalent * g / 150f : 0f
            });
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            slots.RemoveAll(parent, map);
            base.PostDeSpawn(map, mode);
        }

        public override string CompInspectStringExtra()
        {
            if (!Burns || !parent.Spawned || FacilityMath.Atmosphere(parent) == null) return null;
            if (lastFactor <= 0f && !lastOn) return "AO_BurnStarved".Translate();
            return null;
        }
    }

    [StaticConstructorOnStartup]
    public static class HeatSourceInjection
    {
        private static bool OwnsHeatTick(System.Type compClass)
        {
            if (compClass == null || compClass.Assembly == typeof(CompHeatPusher).Assembly) return false;
            return HarmonyLib.AccessTools.DeclaredMethod(compClass, "CompTick", System.Type.EmptyTypes) != null
                || HarmonyLib.AccessTools.DeclaredMethod(compClass, "CompTickRare", System.Type.EmptyTypes) != null;
        }

        static HeatSourceInjection()
        {
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def.category != ThingCategory.Building || def.designationCategory == null) continue;
                if (def.defName.StartsWith("AO_") || def.HasComp(typeof(CompHeatSourceAtmosphere))) continue;
                CompProperties_HeatPusher heat = def.GetCompProperties<CompProperties_HeatPusher>();
                if (heat == null || heat.heatPerSecond == 0f) continue;

                if (OwnsHeatTick(heat.compClass)) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                var props = new CompProperties_HeatSourceAtmosphere();
                def.comps.Add(props);
                props.ResolveReferences(def);
            }
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using AtmosphereOverhaul.Buildings;

        [HarmonyPatch(typeof(CompHeatPusher), nameof(CompHeatPusher.CompTickRare))]
    internal static class CompHeatPusher_CompTickRare_SourcePatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(CompHeatPusher __instance)
        {
            CompHeatSourceAtmosphere ours = __instance.parent.GetComp<CompHeatSourceAtmosphere>();
            return ours == null || !ours.Replaces;
        }
    }

        [HarmonyPatch(typeof(CompHeatPusher), nameof(CompHeatPusher.CompTick))]
    internal static class CompHeatPusher_CompTick_SourcePatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(CompHeatPusher __instance)
        {
            CompHeatSourceAtmosphere ours = __instance.parent.GetComp<CompHeatSourceAtmosphere>();
            return ours == null || !ours.Replaces;
        }
    }
}
