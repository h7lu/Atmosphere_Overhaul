namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public static class TenMeterDiagnostics
    {
        public const double HeightMeters = 10, SeaRoughnessMeters = 0.0002;
        private const double Gravity = 9.80665, Rd = 287.04, Kappa = 287.04 / 1004.64;

        public static double RoughnessLengthMeters(double roughness, double oceanFraction)
        {
            double land = Math.Max(0.01, Math.Min(1, 0.03 * Math.Pow(10, (roughness - 0.24) / 0.3)));
            double o = Math.Max(0, Math.Min(1, oceanFraction));
            return Math.Exp(o * Math.Log(SeaRoughnessMeters) + (1 - o) * Math.Log(land));
        }

        public static double PressurePascals(double surfacePressure, double temperatureK)
            => surfacePressure * Math.Exp(-Gravity * HeightMeters / (Rd * Math.Max(150, temperatureK)));

        public static double TemperatureK(double lowestTheta, double surfacePressure, double groundK)
        {
            double adiabatic = lowestTheta * Math.Pow(PressurePascals(surfacePressure, lowestTheta) / 100000, Kappa);
            return adiabatic + 0.5 * (groundK - adiabatic);
        }

        public static void Wind(double east, double north, double layerHeightMeters, double z0, double oceanFraction, double sinLatitude,
            out double east10, out double north10)
        {
            double scale = Math.Log(HeightMeters / z0) / Math.Log(Math.Max(2 * HeightMeters, layerHeightMeters) / z0);
            double o = Math.Max(0, Math.Min(1, oceanFraction));
            double latitudeDegrees = Math.Asin(Math.Max(-1, Math.Min(1, sinLatitude))) * 180 / Math.PI;
            double angle = (10 * o + 25 * (1 - o)) * Math.PI / 180 * Math.Min(1, Math.Abs(latitudeDegrees) / 10) * Math.Sign(latitudeDegrees);
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            east10 = scale * (east * cos - north * sin); north10 = scale * (east * sin + north * cos);
        }

        public static double RelativeHumidity(double mixingRatio, double temperatureK, double pressure)
            => Math.Max(0, Math.Min(1, mixingRatio / MoistPhysics.Saturation(temperatureK, pressure)));

        public const double LapseRateKPerMeter = 0.0065;
        public static double PressureFactorForHeight(double dzMeters, double temperatureK)
            => Math.Exp(-Gravity * dzMeters / (Rd * Math.Max(150, temperatureK)));

        public static double LayerHeightMeters(double layerTemperatureK, double surfacePressure, double layerPressure)
            => Rd * layerTemperatureK / Gravity * Math.Log(Math.Max(1.0001, surfacePressure / layerPressure));

        public static double MixingRatio(double layerMixingRatio, double oceanFraction, double seaSurfaceK, double surfacePressure)
        {
            double o = Math.Max(0, Math.Min(1, oceanFraction));
            return layerMixingRatio + 0.15 * o * Math.Max(0, MoistPhysics.Saturation(seaSurfaceK, surfacePressure) - layerMixingRatio);
        }
    }
}
