using System.Collections.Generic;
using Verse;

namespace AtmosphereOverhaul.Simulation.Patches
{
    public sealed class TemporalPatchSavedState : IExposable
    {
        public int Width;
        public int Height;
        public int SimulationTick;
        public int SafeCoarseCycles;
        public List<int> SeedIndices;
        public List<int> ActiveCellIndices;
        public List<float> CoreWeights;
        public List<float> VelocityX, VelocityZ, Pressure, Temperature, Moisture, Mist;
        public List<float> RelativeHumidity, Oxygen, GroundTemperature;
        public List<float> ExplosionPressureResidue;
        public List<float> CoarseTargetDivergence;
        public float CoarseUnroofedThermalLoss;
        public float CoarseConfinedThermalGain;
        public int PreviousTick;
        public List<float> PreviousVelocityX, PreviousVelocityZ, PreviousPressure;
        public List<float> PreviousTemperature, PreviousMoisture, PreviousMist;
        public List<float> PreviousRelativeHumidity, PreviousOxygen, PreviousGroundTemperature;
        public double InitialTemperature, InitialMoisture, InitialMist, InitialOxygen;
        public double TemperatureSources, MoistureSources, MistSources, OxygenSources;
        public double TemperatureSinks, MoistureSinks, MistSinks, OxygenSinks;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Width, "width", 0); Scribe_Values.Look(ref Height, "height", 0);
            Scribe_Values.Look(ref SimulationTick, "simulationTick", -1);
            Scribe_Values.Look(ref SafeCoarseCycles, "safeCoarseCycles", 0);
            Scribe_Values.Look(ref PreviousTick, "previousTick", -1);
            Scribe_Collections.Look(ref SeedIndices, "seeds", LookMode.Value);
            Scribe_Collections.Look(ref ActiveCellIndices, "activeCells", LookMode.Value);
            Look(ref CoreWeights, "coreWeights");
            Look(ref VelocityX, "vx"); Look(ref VelocityZ, "vz"); Look(ref Pressure, "pressure");
            Look(ref Temperature, "temperature"); Look(ref Moisture, "moisture"); Look(ref Mist, "mist");
            Look(ref RelativeHumidity, "humidity"); Look(ref Oxygen, "oxygen"); Look(ref GroundTemperature, "ground");
            Look(ref ExplosionPressureResidue, "explosionPressureResidue");
            Look(ref CoarseTargetDivergence, "coarseTargetDivergence");
            Scribe_Values.Look(ref CoarseUnroofedThermalLoss, "coarseUnroofedThermalLoss", 0f);
            Scribe_Values.Look(ref CoarseConfinedThermalGain, "coarseConfinedThermalGain", 0f);
            Look(ref PreviousVelocityX, "previousVx"); Look(ref PreviousVelocityZ, "previousVz");
            Look(ref PreviousPressure, "previousPressure"); Look(ref PreviousTemperature, "previousTemperature");
            Look(ref PreviousMoisture, "previousMoisture"); Look(ref PreviousMist, "previousMist");
            Look(ref PreviousRelativeHumidity, "previousHumidity"); Look(ref PreviousOxygen, "previousOxygen");
            Look(ref PreviousGroundTemperature, "previousGround");
            Scribe_Values.Look(ref InitialTemperature, "ledgerInitialTemperature", 0d);
            Scribe_Values.Look(ref InitialMoisture, "ledgerInitialMoisture", 0d);
            Scribe_Values.Look(ref InitialMist, "ledgerInitialMist", 0d);
            Scribe_Values.Look(ref InitialOxygen, "ledgerInitialOxygen", 0d);
            Scribe_Values.Look(ref TemperatureSources, "ledgerTemperatureSources", 0d);
            Scribe_Values.Look(ref MoistureSources, "ledgerMoistureSources", 0d);
            Scribe_Values.Look(ref MistSources, "ledgerMistSources", 0d);
            Scribe_Values.Look(ref OxygenSources, "ledgerOxygenSources", 0d);
            Scribe_Values.Look(ref TemperatureSinks, "ledgerTemperatureSinks", 0d);
            Scribe_Values.Look(ref MoistureSinks, "ledgerMoistureSinks", 0d);
            Scribe_Values.Look(ref MistSinks, "ledgerMistSinks", 0d);
            Scribe_Values.Look(ref OxygenSinks, "ledgerOxygenSinks", 0d);
        }

        private static void Look(ref List<float> values, string key)
        { Scribe_Collections.Look(ref values, key, LookMode.Value); }
    }
}
