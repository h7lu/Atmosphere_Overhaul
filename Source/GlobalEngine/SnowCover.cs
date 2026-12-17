namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool SnowCover;
        internal float[] SnowWater;
        private double[] snowRainSeen;
        private const double SnowAlbedo = 0.75, WetSnowAlbedo = 0.55, SnowConductivity = 0.3, SnowDensity = 250, SnowHalfCoverMm = 10, MaxSnowMm = 300;

        internal void WriteSnow(System.IO.BinaryWriter w)
        {
            bool present = SnowWater != null && snowRainSeen != null;
            w.Write(present);
            if (present) { AutodriveCheckpoint.WriteArray(w, SnowWater); AutodriveCheckpoint.WriteArray(w, snowRainSeen); }
        }

        internal void ReadSnow(System.IO.BinaryReader r)
        {
            if (!r.ReadBoolean()) { SnowWater = null; snowRainSeen = null; return; }
            int n = Mesh.CellCount; SnowWater = new float[n]; snowRainSeen = new double[n];
            AutodriveCheckpoint.ReadArray(r, SnowWater); AutodriveCheckpoint.ReadArray(r, snowRainSeen);
            for (int c = 0; c < n; c++)
                if (!AutodriveMath.Finite(SnowWater[c]) || SnowWater[c] < 0 || SnowWater[c] > MaxSnowMm + 1) throw new System.IO.InvalidDataException("Invalid checkpoint snow.");
        }

        internal void InitializeSnowFromGround()
        {
            int n = Mesh.CellCount;
            SnowWater = new float[n];
            for (int c = 0; c < n; c++)
                if (LandFraction(c) >= 0.02)
                    SnowWater[c] = (float)(50 * Math.Max(0, Math.Min(1, (MeltK - Moisture.SurfaceDeepTemperature[c]) / 5)));
        }

        private void UpdateSnow()
        {
            int n = Mesh.CellCount;
            if (SnowWater == null) InitializeSnowFromGround();
            if (snowRainSeen == null) { snowRainSeen = (double[])Moisture.RainKg.Clone(); return; }
            double kappa = GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir;
            for (int c = 0; c < n; c++)
            {
                double rain = Moisture.RainKg[c], fell = rain - snowRainSeen[c];
                snowRainSeen[c] = rain;
                if (LandFraction(c) < 0.02) { SnowWater[c] = 0; continue; }
                double air = State.PotentialTemperatureKelvin[7 * n + c] * Math.Pow(LayerCenterPressurePascals[7 * n + c] / 100000, kappa);
                double share = Math.Max(0, Math.Min(1, (MeltK + 1 - air) / 2));
                double swe = SnowWater[c] + share * Math.Max(0, fell) / Mesh.CellAreaSquareMeters[c];
                double tl = Moisture.SurfaceLandTemperature[c];
                if (swe > 0 && tl > MeltK)
                {
                    double cs = landSkinC[c], melt = Math.Min(swe, (tl - MeltK) * cs / FusionJPerKg);
                    swe -= melt; Moisture.SurfaceLandTemperature[c] = tl - melt * FusionJPerKg / cs;
                    MixSurfaceTemperature(c);
                }
                SnowWater[c] = (float)Math.Min(MaxSnowMm, swe);
            }
        }

        private void SnowLand(int c, double albedo0, double skin0, double landTotal, out double albedo, out double skin, out double conductance)
        {
            double g0 = skin0 * OmegaDay;
            albedo = albedo0; skin = skin0; conductance = g0;
            if (!SnowCover || SnowWater == null || SnowWater[c] <= 0) return;
            double swe = SnowWater[c], fs = swe / (swe + SnowHalfCoverMm);
            double wet = Math.Max(0, Math.Min(1, Moisture.SurfaceLandTemperature[c] - (MeltK - 1)));
            albedo = albedo0 + fs * (SnowAlbedo - wet * (SnowAlbedo - WetSnowAlbedo) - albedo0);
            skin = Math.Min(landTotal, (1 - fs) * skin0 + fs * Math.Max(3e4, Math.Min(skin0, 2100 * swe)));
            double snowG = 1 / (1 / g0 + swe / SnowDensity / SnowConductivity);
            conductance = (1 - fs) * g0 + fs * snowG;
        }
    }
}
