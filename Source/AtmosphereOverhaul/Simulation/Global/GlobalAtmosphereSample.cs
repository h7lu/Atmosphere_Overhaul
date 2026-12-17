namespace AtmosphereOverhaul.Simulation.Global
{
    public struct GlobalAtmosphereSample
    {
        public bool IsGpuAutodrive;
        public float Height500Meters;
        public float LowerCloudWaterMillimeters;
        public float GroundTemperatureCelsius;
        public float GroundHeatCelsius;
        public float OceanCurrentHeatCelsius;

        public float LowerTemperatureCelsius;
        public float LowerHumidity01;
        public float LowerPressureSolver;
        public float LowerWindEast;
        public float LowerWindNorth;
        public float LowerVorticity;

        public float UpperTemperatureCelsius;
        public float UpperHumidity01;
        public float UpperSpecificHumidity;
        public float UpperPressureSolver;
        public float UpperWindEast;
        public float UpperWindNorth;

        public float CloudCoverage01;
        public float UpperCloudWaterMillimeters;
        public float SubgridEddyEnergy01;
        public float PrecipitationChance01;
    }
}
