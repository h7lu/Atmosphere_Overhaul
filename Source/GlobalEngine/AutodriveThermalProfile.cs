namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class AutodriveThermalProfile
    {
        public const string Id = "anchored-logtheta-v1";

        public const double ReferencePressurePascals = 100000;
        public const double AnchorPressurePascals = 96000;
        public const double EquatorialAnchorThetaKelvin = 296.0922498006123;
        public const double MeridionalContrastKelvin = 28;
        public const double LogPressureSlopeKelvin = 30;
        public const double UpperTemperatureFloorKelvin = 200;

        public static double PotentialTemperature(double pressurePascals, double latitudeY)
        {
            if (!AutodriveMath.Finite(pressurePascals) || pressurePascals <= 0
                || !AutodriveMath.Finite(latitudeY) || latitudeY < -1.000001 || latitudeY > 1.000001)
                throw new ArgumentOutOfRangeException();
            double kappa = GlobalAtmosphereV2Constants.GasConstantDryAir
                / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            double exner = Math.Pow(pressurePascals / ReferencePressurePascals, kappa);
            double troposphere = EquatorialAnchorThetaKelvin
                - MeridionalContrastKelvin * latitudeY * latitudeY
                + LogPressureSlopeKelvin * Math.Log(AnchorPressurePascals / pressurePascals);
            return Math.Max(troposphere, UpperTemperatureFloorKelvin / exner);
        }
    }
}
