using Verse;

namespace AtmosphereOverhaul
{
    public sealed class AtmosphereOverhaulSettings : ModSettings
    {
        public static readonly int[] AllowedSimulationIntervals = new int[] { 3, 6, 12, 20, 30 };

        public int simulationIntervalTicks = 6;
        public bool usePrecompiledBurst = true;
        public int globalEngineOverride = 2;
        public int weatherEngine = 0;
        public int autodriveSupervisorMode = 2;
        public float globalLatentHeatingFactor = 0.6553f;
        public float globalSurfaceDragFactor = 0.45f;
        public float globalHyperviscosityHours = 6f;
        public float globalCycloneTranslationScale = 1.5f;
        public float globalCycloneGenesisPerDay = 0.4f;
        public int globalCycloneMaxStorms = 6;
        public bool globalCycloneDetectionGenesis = true;
        public bool globalMoistConvection = false;
        public bool globalAtmosphericRadiation = true;
        public bool localWindCarriesOffMap = false;
        public float thirstScale = 0f;
        public bool globalDrivesMapWeather = true;
        public float plantThirstScale = 0f;
        public bool plantSway = true;
        public float roofWindScale = 1f, roofPressureScale = 1f, wallWindScale = 1f, wallPressureScale = 1f;
        public float furnitureWindScale = 1f, windThrowsScale = 1f, windCarriesScale = 1f;
        public float dampAirScale = 1f;
        public float explosionWaveScale = 1f;
        public float heatIndexScale = 0.5f;
        public float animalHeatIndexScale = 0f;
        public bool compactReadout = false;
        public bool naturalTornadoes = false;

        public static bool NaturalTornadoes => AtmosphereOverhaulMod.Settings != null && AtmosphereOverhaulMod.Settings.naturalTornadoes;
        public const float MaxScale = 3f;
        public static float ThirstScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.thirstScale;
        public static float RoofWindScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.roofWindScale;
        public static float RoofPressureScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.roofPressureScale;
        public static float WallWindScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.wallWindScale;
        public static float WallPressureScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.wallPressureScale;
        public static float FurnitureWindScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.furnitureWindScale;
        public static float WindThrowsScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.windThrowsScale;
        public static float WindCarriesScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.windCarriesScale;
        public const float BaseBlastPressureFactor = 0.5f;
        public static float ExplosionWaveScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.explosionWaveScale;
        public static float DampAirScale => AtmosphereOverhaulMod.Settings == null ? 1f : AtmosphereOverhaulMod.Settings.dampAirScale;
        public static float HeatIndexScale => AtmosphereOverhaulMod.Settings == null ? 0.5f : AtmosphereOverhaulMod.Settings.heatIndexScale;
        public static float AnimalHeatIndexScale => AtmosphereOverhaulMod.Settings == null ? 0f : AtmosphereOverhaulMod.Settings.animalHeatIndexScale;
        public static bool RoofWindDamage => RoofWindScale > 0f;
        public static bool RoofPressureDamage => RoofPressureScale > 0f;
        public static bool WallWindDamage => WallWindScale > 0f;
        public static bool WallPressureDamage => WallPressureScale > 0f;
        public static bool FurnitureWindDamage => FurnitureWindScale > 0f;
        public static bool WindThrowsPawns => WindThrowsScale > 0f;
        public static bool WindCarriesItems => WindCarriesScale > 0f;
        public static bool CompactReadout => AtmosphereOverhaulMod.Settings != null && AtmosphereOverhaulMod.Settings.compactReadout;
        public static bool DampAirAilmentsOn => DampAirScale > 0f;
        public static bool PlantSwayOn => AtmosphereOverhaulMod.Settings == null || AtmosphereOverhaulMod.Settings.plantSway;

        public static int SimulationIntervalTicks
        {
            get
            {
                AtmosphereOverhaulSettings settings = AtmosphereOverhaulMod.Settings;
                if (settings == null)
                {
                    return 6;
                }

                return ClampToAllowed(settings.simulationIntervalTicks);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref simulationIntervalTicks, "simulationIntervalTicks", 6);
            Scribe_Values.Look(ref localWindCarriesOffMap, "localWindCarriesOffMap", false);
            Scribe_Values.Look(ref thirstScale, "pawnThirstScaleV1", 0f);
            Scribe_Values.Look(ref plantThirstScale, "plantThirstScaleV2", 0f);
            plantThirstScale = UnityEngine.Mathf.Clamp(plantThirstScale, 0f, 8f);
            Scribe_Values.Look(ref plantSway, "plantSwayV1", true);
            Scribe_Values.Look(ref roofWindScale, "roofWindScaleV1", 1f);
            Scribe_Values.Look(ref roofPressureScale, "roofPressureScaleV1", 1f);
            Scribe_Values.Look(ref wallWindScale, "wallWindScaleV1", 1f);
            Scribe_Values.Look(ref wallPressureScale, "wallPressureScaleV1", 1f);
            Scribe_Values.Look(ref furnitureWindScale, "furnitureWindScaleV1", 1f);
            Scribe_Values.Look(ref windThrowsScale, "windThrowsScaleV1", 1f);
            Scribe_Values.Look(ref windCarriesScale, "windCarriesScaleV1", 1f);
            Scribe_Values.Look(ref dampAirScale, "dampAirScaleV1", 1f);
            Scribe_Values.Look(ref explosionWaveScale, "explosionWaveScaleV1", 1f);
            Scribe_Values.Look(ref heatIndexScale, "heatIndexScaleV1", 0.5f);
            Scribe_Values.Look(ref animalHeatIndexScale, "animalHeatIndexScaleV1", 0f);
            explosionWaveScale = UnityEngine.Mathf.Clamp(explosionWaveScale, 0f, MaxScale);
            heatIndexScale = UnityEngine.Mathf.Clamp(heatIndexScale, 0f, MaxScale);
            animalHeatIndexScale = UnityEngine.Mathf.Clamp(animalHeatIndexScale, 0f, MaxScale);
            thirstScale = UnityEngine.Mathf.Clamp(thirstScale, 0f, MaxScale);
            roofWindScale = UnityEngine.Mathf.Clamp(roofWindScale, 0f, MaxScale);
            roofPressureScale = UnityEngine.Mathf.Clamp(roofPressureScale, 0f, MaxScale);
            wallWindScale = UnityEngine.Mathf.Clamp(wallWindScale, 0f, MaxScale);
            wallPressureScale = UnityEngine.Mathf.Clamp(wallPressureScale, 0f, MaxScale);
            furnitureWindScale = UnityEngine.Mathf.Clamp(furnitureWindScale, 0f, MaxScale);
            windThrowsScale = UnityEngine.Mathf.Clamp(windThrowsScale, 0f, MaxScale);
            windCarriesScale = UnityEngine.Mathf.Clamp(windCarriesScale, 0f, MaxScale);
            dampAirScale = UnityEngine.Mathf.Clamp(dampAirScale, 0f, MaxScale);
            Scribe_Values.Look(ref compactReadout, "compactReadoutV1", false);
            Scribe_Values.Look(ref weatherEngine, "weatherEngineV1", 0);
            if (weatherEngine < 0 || weatherEngine > 1) weatherEngine = 0;
            Scribe_Values.Look(ref globalEngineOverride, "globalEngineOverride", 2);
            if (globalEngineOverride < -1 || globalEngineOverride > 2) globalEngineOverride = 2;
            simulationIntervalTicks = ClampToAllowed(simulationIntervalTicks);
        }

        public static int ClampToAllowed(int value)
        {
            int best = AllowedSimulationIntervals[0];
            int bestDistance = System.Math.Abs(value - best);
            for (int i = 1; i < AllowedSimulationIntervals.Length; i++)
            {
                int candidate = AllowedSimulationIntervals[i];
                int distance = System.Math.Abs(value - candidate);
                if (distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }

            return best;
        }
    }
}
