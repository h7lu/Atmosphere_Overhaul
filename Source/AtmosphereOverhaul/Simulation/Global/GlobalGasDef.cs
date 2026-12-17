using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Simulation.Global
{
        public sealed class GlobalGasDef : Def
    {
        public int tracerIndex;

        public Color color = Color.white;
        public float renderRadius = 1.006f;
        public int renderQueue = 3536;
        public float displayFloor = 0.1f;

        public float lifetimeHours = 48f, washoutPerMm = 0.1f, ventFraction = 0.25f;

        public List<GlobalGasTileSource> sources = new List<GlobalGasTileSource>();
        public float windThresholdMps = 9f, windScale = 0.0025f;
        public int dryHours = 24;
        public float episodeMeanDays = 30f, episodeMinDays = 1f, episodeMaxDays = 5f;
        public int randomEpisodeSources;
        public float randomEpisodePerHour = 1.5f;
        public float pollutionPerHour;

        public List<GlobalGasMapEffect> mapConditions = new List<GlobalGasMapEffect>();
        public string mapWeather;
        public string mapWeatherFallback;
        public float weatherThreshold = 1f;
        public FloatRange weatherEpisodeHours = new FloatRange(3f, 24f);

        public string readoutLabel;

        public string ReadoutLabel => !readoutLabel.NullOrEmpty() ? readoutLabel : LabelCap.ToString();

                public float DensityThreshold => mapConditions != null && mapConditions.Count > 0 ? mapConditions[0].threshold : weatherThreshold;

        public static List<GlobalGasDef> All => DefDatabase<GlobalGasDef>.AllDefsListForReading;

        public static GlobalGasDef ForTracer(int k)
        {
            var all = All;
            for (int i = 0; i < all.Count; i++) if (all[i].tracerIndex == k) return all[i];
            return null;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (tracerIndex < 0 || tracerIndex >= GlobalWeatherSystems.GasCount) yield return "tracerIndex must be 0.." + (GlobalWeatherSystems.GasCount - 1);
        }
    }

    public sealed class GlobalGasTileSource
    {
        public string biome, mutator;
        public float steadyPerHour, windWeight, episodePerHour;
    }

    public sealed class GlobalGasMapEffect
    {
        public string condition;
        public float threshold = 1f;
        public float thresholdIfAlone = -1f;
        public FloatRange episodeHours;
    }
}
