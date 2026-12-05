using HarmonyLib;
using AtmosphereOverhaul.Simulation.Global;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul
{
    public sealed class AtmosphereOverhaulMod : Mod
    {
        public static AtmosphereOverhaulSettings Settings { get; private set; }

        public AtmosphereOverhaulMod(ModContentPack content)
            : base(content)
        {
            Settings = GetSettings<AtmosphereOverhaulSettings>();
            WeatherEngineChoice.Capture(Settings);
            AtmosphereTuningManager.Initialize(content);
            if (WeatherEngineChoice.UsesSimulator) Simulation.Global.GpuAutodriveGlobalClimateEngine.Initialize(content.RootDir);
            Simulation.Burst.BurstBackend.Initialize(content.RootDir);
            Simulation.Burst.BurstBackend.Enabled = Settings.usePrecompiledBurst;
            Log.Message("[AtmosphereOverhaul] " + Simulation.Burst.BurstBackend.Status);
            Harmony harmony = new Harmony("h7lu.AtmosphereOverhaul");
            harmony.PatchAll();
            Harmony = harmony;
        }

        public static Harmony Harmony { get; private set; }

        public override string SettingsCategory()
        {
            return "AO_Settings_Category".Translate();
        }

        private static void ChooseWeatherEngine(WeatherEngineKind choice)
        {
            if ((int)choice == Settings.weatherEngine) return;
            if (choice == WeatherEngineKind.Simulator && WeatherEngineChoice.Active == WeatherEngineKind.VanillaDerivation)
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("AO_Settings_WeatherEngineWarning".Translate(),
                    delegate { Settings.weatherEngine = (int)WeatherEngineKind.Simulator; }));
                return;
            }
            Settings.weatherEngine = (int)choice;
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Listing_Standard listing = new Listing_Standard();
            Rect view = new Rect(0f, 0f, inRect.width - 20f, 880f);
            Widgets.BeginScrollView(inRect, ref settingsScroll, view);
            listing.Begin(view);
            listing.ColumnWidth = (view.width - 34f) / 2f;
            listing.Label("AO_Settings_WeatherEngine".Translate());
            if (listing.RadioButton("AO_Settings_WeatherEngineSimulator".Translate(), Settings.weatherEngine == (int)WeatherEngineKind.Simulator, 18f,
                "AO_Settings_WeatherEngineSimulatorTip".Translate())) ChooseWeatherEngine(WeatherEngineKind.Simulator);
            if (listing.RadioButton("AO_Settings_WeatherEngineVanilla".Translate(), Settings.weatherEngine == (int)WeatherEngineKind.VanillaDerivation, 18f,
                "AO_Settings_WeatherEngineVanillaTip".Translate())) ChooseWeatherEngine(WeatherEngineKind.VanillaDerivation);
            if (Settings.weatherEngine != (int)WeatherEngineChoice.Active)
            {
                GUI.color = new Color(1f, 0.85f, 0.4f);
                listing.Label("AO_Settings_WeatherEngineRestart".Translate());
                GUI.color = Color.white;
            }
            listing.Gap();
            int[] options = AtmosphereOverhaulSettings.AllowedSimulationIntervals;
            int selectedIndex = System.Array.IndexOf(options, AtmosphereOverhaulSettings.SimulationIntervalTicks);
            if (selectedIndex < 0) selectedIndex = options.Length - 1;
            int selected = options[selectedIndex];
            listing.Label((selected == LocalAtmosphereSettings.DefaultSimulationIntervalTicks
                ? "AO_Settings_IntervalDefault" : "AO_Settings_Interval").Translate(selected));
            int newIndex = Mathf.RoundToInt(listing.Slider(selectedIndex, 0f, options.Length - 1));
            Settings.simulationIntervalTicks = options[Mathf.Clamp(newIndex, 0, options.Length - 1)];
            if (Settings.simulationIntervalTicks >= 20)
            {
                GUI.color = new Color(1f, 0.55f, 0.35f);
                float warningHeight = Text.CalcHeight("AO_Settings_IntervalWarning".Translate(), listing.ColumnWidth);
                listing.Label("AO_Settings_IntervalWarning".Translate(), warningHeight);
                GUI.color = Color.white;
            }

            listing.Gap();
            listing.CheckboxLabeled("AO_Settings_WindOffMap".Translate(), ref Settings.localWindCarriesOffMap);
            listing.CheckboxLabeled("AO_Settings_PlantSway".Translate(), ref Settings.plantSway);
            listing.CheckboxLabeled("AO_Settings_CompactReadout".Translate(), ref Settings.compactReadout);
            listing.NewColumn();
            GUI.color = new Color(0.8f, 0.8f, 0.8f);
            listing.Label("AO_Settings_ScaleHint".Translate());
            GUI.color = Color.white;
            ScaleSlider(listing, "AO_Settings_Thirst", ref Settings.thirstScale);
            listing.Label("AO_Settings_CropWater".Translate(Settings.plantThirstScale.ToString("0.00")));
            Settings.plantThirstScale = Mathf.Round(listing.Slider(Settings.plantThirstScale, 0f, 8f) * 4f) / 4f;
            ScaleSlider(listing, "AO_Settings_DampAir", ref Settings.dampAirScale);
            ScaleSlider(listing, "AO_Settings_HeatIndex", ref Settings.heatIndexScale);
            ScaleSlider(listing, "AO_Settings_AnimalHeatIndex", ref Settings.animalHeatIndexScale);
            ScaleSlider(listing, "AO_Settings_WallWind", ref Settings.wallWindScale);
            ScaleSlider(listing, "AO_Settings_WallPressure", ref Settings.wallPressureScale);
            ScaleSlider(listing, "AO_Settings_RoofWind", ref Settings.roofWindScale);
            ScaleSlider(listing, "AO_Settings_RoofPressure", ref Settings.roofPressureScale);
            ScaleSlider(listing, "AO_Settings_FurnitureWind", ref Settings.furnitureWindScale);
            ScaleSlider(listing, "AO_Settings_WindThrowsPawns", ref Settings.windThrowsScale);
            ScaleSlider(listing, "AO_Settings_WindCarriesItems", ref Settings.windCarriesScale);
            ScaleSlider(listing, "AO_Settings_ExplosionWave", ref Settings.explosionWaveScale);
            listing.End();
            Widgets.EndScrollView();
        }

        private static Vector2 settingsScroll;

        private static void ScaleSlider(Listing_Standard listing, string key, ref float value)
        {
            listing.Label(key.Translate(value.ToString("0.00")));
            value = Mathf.Round(listing.Slider(value, 0f, AtmosphereOverhaulSettings.MaxScale) * 20f) / 20f;
        }
    }
}
