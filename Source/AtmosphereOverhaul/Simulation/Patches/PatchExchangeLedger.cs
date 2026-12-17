namespace AtmosphereOverhaul.Simulation.Patches
{
        public sealed class PatchExchangeLedger
    {
        public double InitialTemperature;
        public double InitialMoisture;
        public double InitialMist;
        public double InitialOxygen;
        public double InitialGas;
        public double TemperatureSources;
        public double MoistureSources;
        public double MistSources;
        public double OxygenSources;
        public double GasSources;
        public double TemperatureSinks;
        public double MoistureSinks;
        public double MistSinks;
        public double OxygenSinks;
        public double GasSinks;

        public void Clear()
        {
            InitialTemperature = InitialMoisture = InitialMist = InitialOxygen = InitialGas = 0d;
            TemperatureSources = MoistureSources = MistSources = OxygenSources = GasSources = 0d;
            TemperatureSinks = MoistureSinks = MistSinks = OxygenSinks = GasSinks = 0d;
        }
    }
}
