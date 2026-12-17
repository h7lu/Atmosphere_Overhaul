namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public sealed class AutodriveSurfaceTiles
    {
        public readonly float[] LatitudeRadians, LongitudeRadians, BaseTemperatureCelsius;
        public readonly float[] OceanCurrentHeatCelsius, Albedo, HeatCapacity, Roughness;
        public readonly float[] MoistureAvailability, IceFraction, ElevationMeters;
        public readonly bool[] Ocean;

        public float[] SeasonalCos, SeasonalSin;

        public int Count => LatitudeRadians.Length;

        public AutodriveSurfaceTiles(float[] latitudeRadians, float[] longitudeRadians,
            float[] baseTemperatureCelsius, float[] oceanCurrentHeatCelsius, float[] albedo,
            float[] heatCapacity, float[] roughness, float[] moistureAvailability,
            bool[] ocean, float[] iceFraction, float[] elevationMeters)
        {
            LatitudeRadians = latitudeRadians; LongitudeRadians = longitudeRadians;
            BaseTemperatureCelsius = baseTemperatureCelsius; OceanCurrentHeatCelsius = oceanCurrentHeatCelsius;
            Albedo = albedo; HeatCapacity = heatCapacity; Roughness = roughness;
            MoistureAvailability = moistureAvailability; Ocean = ocean;
            IceFraction = iceFraction; ElevationMeters = elevationMeters;
            int n = latitudeRadians?.Length ?? 0;
            if (n == 0 || longitudeRadians?.Length != n || baseTemperatureCelsius?.Length != n
                || oceanCurrentHeatCelsius?.Length != n || albedo?.Length != n || heatCapacity?.Length != n
                || roughness?.Length != n || moistureAvailability?.Length != n || ocean?.Length != n
                || iceFraction?.Length != n || elevationMeters?.Length != n)
                throw new ArgumentException("Surface tile arrays must have the same nonzero length.");
        }
    }

    public sealed partial class AutodriveSession
    {
        public void ConfigureSurface(AutodriveSurfaceTiles tiles, bool initializeDynamic)
            => ConfigureSurface(AggregateSurface(tiles), initializeDynamic);

        internal AutodriveSurface AggregateSurface(AutodriveSurfaceTiles tiles)
        {
            if (tiles == null) throw new ArgumentNullException(nameof(tiles));
            var surface = new AutodriveSurface(ColumnCount); int seed = 0;
            for (int i = 0; i < tiles.Count; i++)
            {
                seed = FindNearestColumn(tiles.LatitudeRadians[i], tiles.LongitudeRadians[i], seed);
                surface.Weight[seed] += 1;
                surface.BaseTemperatureK[seed] += tiles.BaseTemperatureCelsius[i] + tiles.OceanCurrentHeatCelsius[i] + 273.15f;
                surface.CurrentOffsetK[seed] += tiles.OceanCurrentHeatCelsius[i];
                surface.Albedo[seed] += tiles.Albedo[i]; surface.HeatCapacity[seed] += tiles.HeatCapacity[i];
                surface.Roughness[seed] += tiles.Roughness[i]; surface.MoistureAvailability[seed] += tiles.MoistureAvailability[i];
                surface.OceanFraction[seed] += tiles.Ocean[i] ? 1 : 0; surface.IceFraction[seed] += tiles.IceFraction[i];
                surface.ElevationMeters[seed] += tiles.ElevationMeters[i];
                if (tiles.SeasonalCos != null && tiles.SeasonalSin != null)
                { surface.SeasonalCos[seed] += tiles.SeasonalCos[i]; surface.SeasonalSin[seed] += tiles.SeasonalSin[i]; }
            }
            return surface;
        }
    }
}
