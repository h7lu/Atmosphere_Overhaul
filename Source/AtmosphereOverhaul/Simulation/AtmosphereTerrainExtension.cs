using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public enum AtmosphereGroundMode
    {
                Normal = 0,

                Fixed = 1,

                Capped = 2
    }

        public sealed class AtmosphereTerrainExtension : DefModExtension
    {
                public AtmosphereGroundMode mode = AtmosphereGroundMode.Normal;

                public float fixedTemperature = 0f;

                public float minTemperature = -1000f;

                public float maxTemperature = 1000f;

                public float albedo = float.NaN;

                public float thermalRate = float.NaN;

                public float roofPressureTolerancePa = -1f;

                public float wallPressureToleranceFactor = -1f;

                public int drinkable = -1;

                public float soilWaterCapacityMm = -1f;

                public int alwaysWetSoil = -1;

                public float drainedWaterMm = -1f;

                public float wallWindToleranceFactor = -1f;
        public float roofWindToleranceFactor = -1f;
    }
}
