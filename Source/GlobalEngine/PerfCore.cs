using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal void InitializeAutodrivePerfState(float amplitude)
        {
            InitializeDryRest();
            for (int c = 0; c < Mesh.CellCount; c++)
            {
                double ps = State.SurfacePressurePascals[c];
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    double pressure = VerticalCoordinate.LayerCenterPressurePascals(layer, (float)ps);
                    State.PotentialTemperatureKelvin[layer * Mesh.CellCount + c] =
                        (float)AutodriveThermalProfile.PotentialTemperature(pressure, Mesh.CellCenterY[c]);
                }
            }
            ApplyPerfPerturbation(amplitude, false);
        }

        private void ApplyPerfPerturbation(float amplitude, bool applyLegacyLatitudeGradient)
        {
            double[] oldCenters = { 85, 160, 250, 360, 480, 600, 720, 830, 915, 975 };
            for (int c = 0; c < Mesh.CellCount; c++)
            {
                Vector3 center = CellVector(c);
                float latitude = Mathf.Asin(Mathf.Clamp(center.y, -1, 1));
                float longitude = Mathf.Atan2(center.z, center.x);
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    double pressure = VerticalCoordinate.LayerCenterPressurePascals(layer, 100000) / 100;
                    int lo = 0;
                    while (lo < 8 && pressure > oldCenters[lo + 1]) lo++;
                    float originalLevel = (float)Math.Max(0, Math.Min(9,
                        lo + (pressure - oldCenters[lo]) / (oldCenters[lo + 1] - oldCenters[lo])));
                    float perturbation = 0;
                    for (int mode = 2; mode <= 20; mode++)
                        perturbation += amplitude * Mathf.Cos(longitude * mode + mode * 2.39996323f);
                    State.PotentialTemperatureKelvin[layer * Mesh.CellCount + c] +=
                        (applyLegacyLatitudeGradient ? -28f * Mathf.Sin(latitude) * Mathf.Sin(latitude) : 0)
                        + Bell(originalLevel, 5, 4.5f) * Mathf.Cos(latitude) * perturbation;
                }
            }
            ReconstructHydrostaticState();
            InitializeGeostrophicWindFromHydrostaticPressure();
            ProjectAllLayerWindsDivergenceFree(100, 1e-7);
            State.ElapsedSeconds = 0;
        }
    }
}
