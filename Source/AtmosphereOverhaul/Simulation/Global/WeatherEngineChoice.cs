namespace AtmosphereOverhaul.Simulation.Global
{
    public enum WeatherEngineKind
    {
                Simulator = 0,
                VanillaDerivation = 1
    }

        public static class WeatherEngineChoice
    {
        public static WeatherEngineKind Active { get; private set; } = WeatherEngineKind.Simulator;

        public static bool UsesSimulator { get { return Active == WeatherEngineKind.Simulator; } }

        public static void Capture(AtmosphereOverhaulSettings settings)
        {
            Active = settings != null && settings.weatherEngine == (int)WeatherEngineKind.VanillaDerivation
                ? WeatherEngineKind.VanillaDerivation : WeatherEngineKind.Simulator;
        }
    }
}
