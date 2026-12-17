using System.Collections.Generic;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public sealed class BuildingAtmosphereExtension : DefModExtension
    {
                public float pressureToleranceFactor = 1f;
                public float windToleranceFactor = 1f;
                public float airLeakFactor = 1f;
                public float heatExchangeFactor = 1f;
                public bool airPassable;
                public float airFillPercent = -1f;

                public static float AirFill(ThingDef def)
        {
            BuildingAtmosphereExtension ext = For(def);
            return ext.airPassable && ext.airFillPercent >= 0f ? ext.airFillPercent : def.fillPercent;
        }

        private static readonly Dictionary<ThingDef, BuildingAtmosphereExtension> Cache = new Dictionary<ThingDef, BuildingAtmosphereExtension>();
        private static readonly BuildingAtmosphereExtension Defaults = new BuildingAtmosphereExtension();
                private static readonly BuildingAtmosphereExtension AirlockDefaults = new BuildingAtmosphereExtension
        { airLeakFactor = 0f, pressureToleranceFactor = 1000000f, windToleranceFactor = 3f };

                public static BuildingAtmosphereExtension For(ThingDef def)
        {
            if (def == null) return Defaults;
            BuildingAtmosphereExtension ext;
            if (!Cache.TryGetValue(def, out ext))
            {
                ext = def.GetModExtension<BuildingAtmosphereExtension>();
                if (ext == null)
                    ext = def.thingClass != null && typeof(Building_VacBarrier).IsAssignableFrom(def.thingClass) ? AirlockDefaults : Defaults;
                Cache[def] = ext;
            }
            return ext;
        }
    }
}
