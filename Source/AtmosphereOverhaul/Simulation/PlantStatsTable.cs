using System.Collections.Generic;
using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public static class PlantStatsTable
    {
        public struct PlantAtmosphereStats
        {
            public float CanopyShade;
            public float Transpiration;
        }

        private const float TreeShade = 0.70f;
        private const float TreeTranspiration = 0.15f;
        private const float BushShade = 0.30f;
        private const float BushTranspiration = 0.08f;
        private const float SmallPlantShade = 0.05f;
        private const float SmallPlantTranspiration = 0.03f;

        private static readonly Dictionary<ThingDef, PlantAtmosphereStats> Cache =
            new Dictionary<ThingDef, PlantAtmosphereStats>();
        private static readonly object CacheLock = new object();

        public static PlantAtmosphereStats Lookup(ThingDef def)
        {
            if (def == null)
            {
                return default(PlantAtmosphereStats);
            }

            lock (CacheLock)
            {
                if (Cache.TryGetValue(def, out PlantAtmosphereStats cached))
                {
                    return cached;
                }

                PlantAtmosphereStats stats = ComputeStats(def);
                Cache[def] = stats;
                return stats;
            }
        }

        private static PlantAtmosphereStats ComputeStats(ThingDef def)
        {
            PlantAtmosphereExtension ext = def.GetModExtension<PlantAtmosphereExtension>();
            if (ext != null)
            {
                return new PlantAtmosphereStats
                {
                    CanopyShade = ext.canopyShade,
                    Transpiration = ext.transpiration
                };
            }

            if (def.plant == null)
            {
                return default(PlantAtmosphereStats);
            }

            if (def.plant.IsTree)
            {
                return new PlantAtmosphereStats
                {
                    CanopyShade = TreeShade,
                    Transpiration = TreeTranspiration
                };
            }

            if (def.fillPercent > 0.15f)
            {
                return new PlantAtmosphereStats
                {
                    CanopyShade = BushShade,
                    Transpiration = BushTranspiration
                };
            }

            return new PlantAtmosphereStats
            {
                CanopyShade = SmallPlantShade,
                Transpiration = SmallPlantTranspiration
            };
        }
    }
}
