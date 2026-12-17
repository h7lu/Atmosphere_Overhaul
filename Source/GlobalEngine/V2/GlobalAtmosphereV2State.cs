namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed class GlobalAtmosphereV2State
    {
        public int FrameTick = -1;
        public double ElapsedSeconds;
        public readonly float[] SurfacePressurePascals;
        public readonly float[] PotentialTemperatureKelvin;
        public readonly float[] EdgeNormalWindMetersPerSecond;

        public GlobalAtmosphereV2State(int columnCount, int edgeCount)
        {
            if (columnCount <= 0 || edgeCount <= 0)
            {
                throw new ArgumentOutOfRangeException("V2 state dimensions must be positive.");
            }

            SurfacePressurePascals = new float[columnCount];
            PotentialTemperatureKelvin = new float[columnCount * GlobalAtmosphereV2Constants.LayerCount];
            EdgeNormalWindMetersPerSecond = new float[edgeCount * GlobalAtmosphereV2Constants.LayerCount];
        }

        public int LayerCellIndex(int columnIndex, int layerIndex)
        {
            return layerIndex * SurfacePressurePascals.Length + columnIndex;
        }
    }
}
