using Verse;

namespace AtmosphereOverhaul.Simulation
{
        public sealed class PlantAtmosphereExtension : DefModExtension
    {
                public float canopyShade = 0f;

                public float transpiration = 0f;

                public float leafArea = -1f;

                public float waterUseFactor = -1f;

                public float minPressureHpa = -1f;
    }
}
