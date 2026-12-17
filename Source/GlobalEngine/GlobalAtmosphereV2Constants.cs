namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class GlobalAtmosphereV2Constants
    {
        public const int LayerCount = 8;
        public const int InterfaceCount = LayerCount + 1;
        public const float PlanetRadiusMeters = 6371000f;
        public const float StandardPressurePascals = 100000f;
        public const float ModelTopPressurePascals = 5000f;
        public const float GasConstantDryAir = 287.05f;
        public const float SpecificHeatDryAir = 1004f;
        public const float SpecificHeatConstantVolumeDryAir = SpecificHeatDryAir - GasConstantDryAir;
        public const float GravityMetersPerSecondSquared = 9.80665f;
        public const float EarthRotationRadiansPerSecond = 7.2921159e-5f;

        public static readonly float[] InitialInterfaceB =
        {
            0f, 10f / 95f, 20f / 95f, 33f / 95f, 47f / 95f,
            61f / 95f, 75f / 95f, 87f / 95f, 1f
        };
    }
}
