namespace AtmosphereOverhaul.Simulation.Global.V2
{
    public sealed class AutodriveSurface
    {
        public readonly float[] Weight, BaseTemperatureK, Albedo, HeatCapacity, Roughness;
        public readonly float[] MoistureAvailability, OceanFraction, IceFraction, ElevationMeters;

        public readonly float[] SeasonalCos, SeasonalSin;

        public readonly float[] CurrentOffsetK;

        public int ColumnCount => Weight.Length;

        public AutodriveSurface(int columnCount)
        {
            if (columnCount <= 0) throw new ArgumentOutOfRangeException(nameof(columnCount));
            Weight = new float[columnCount]; BaseTemperatureK = new float[columnCount]; CurrentOffsetK = new float[columnCount];
            Albedo = new float[columnCount]; HeatCapacity = new float[columnCount];
            Roughness = new float[columnCount]; MoistureAvailability = new float[columnCount];
            OceanFraction = new float[columnCount]; IceFraction = new float[columnCount];
            ElevationMeters = new float[columnCount];
            SeasonalCos = new float[columnCount]; SeasonalSin = new float[columnCount];
        }
    }
}
