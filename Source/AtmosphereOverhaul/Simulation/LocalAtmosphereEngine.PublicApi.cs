namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
                internal void HoldCell(int i, float celsius, float relativeHumidity, float oxygenPercent, float pascals, bool still,
            LocalAtmosphereSettings settings)
        {
            if ((uint)i >= (uint)Size || ObstacleMask[i] <= 0f) return;
            if (!float.IsNaN(celsius)) Temperature.Read[i] = celsius;
            if (!float.IsNaN(relativeHumidity) && settings != null)
            {
                float rh = relativeHumidity < 0f ? 0f : relativeHumidity > 1f ? 1f : relativeHumidity;
                Moisture.Read[i] = rh * AtmosphereThermodynamicKernel.VaporCapacity(Temperature.Read[i], settings);
                RelativeHumidity.Read[i] = rh;
                Mist.Read[i] = 0f;
            }
            if (!float.IsNaN(oxygenPercent))
            {
                float o = oxygenPercent < 0f ? 0f : oxygenPercent > 100f ? 100f : oxygenPercent;
                Oxygen.Read[i] = (byte)(o + 0.5f);
                if (oxygenResidual != null && i < oxygenResidual.Length) oxygenResidual[i] = 0f;
            }
            if (!float.IsNaN(pascals) && compressibleActive && StoredPressurePa != null)
                StoredPressurePa[i] = (pascals < 0f ? 0f : pascals) - AmbientSurfacePressurePa;
            if (still)
            {
                VelocityX.Read[i] = 0f;
                VelocityZ.Read[i] = 0f;
            }
        }
    }
}
