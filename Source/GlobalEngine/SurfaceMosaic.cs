namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private const double WaterInertia = 0.92, WaterAlbedo = 0.08, IceSkinCapacity = 2e5, IceAlbedo = 0.72;
        private const double LandRestoringDays = 24;

        internal double BulkTransfer = 1.2e-3;

        internal double SeaRestoringDays = 30;

        private const double IceConductivity = 2.2, OmegaDay = 2 * Math.PI / 86400;
        private double[] basalGrowthJ;

        internal double CloudOpticalScale = 0.2;

        internal double SolarScale = 1;

        internal double EvaporationWindCap = 20;

        internal bool OceanTargetDamping = true;

        internal double OceanSeasonalShare = 0.25;
        private float[] landAlbedo0, landInertia0, landMoisture0;
        private float[] landFraction, seaIceShare, landSkinC, landSlabC, seaSkinC, seaSlabC, mosaicStatic;
        private float[] surfaceTransmission;
        internal bool SurfaceMosaicEnabled => landSkinC != null;

        internal double LandSkinHeatCapacity(int column) => landSkinC == null ? 0 : landSkinC[column];

        internal static double LandSkinCapacity(double moisture) => (0.12 + 0.23 * Math.Max(0, Math.Min(0.7, moisture)) / 0.7) * 1e6;

        private void DeriveLandProperties()
        {
            int n = Mesh.CellCount;
            landAlbedo0 = new float[n]; landInertia0 = new float[n]; landMoisture0 = new float[n];
            for (int c = 0; c < n; c++)
            {
                double ocean = surfaceOcean[c], land = 1 - ocean, ice = Math.Min(surfaceIce[c], ocean);
                if (land < 0.02) { landAlbedo0[c] = 0.2f; landInertia0[c] = 0.3f; landMoisture0[c] = 0.3f; continue; }
                landAlbedo0[c] = Clamp((float)((surfaceAlbedo[c] - ocean * WaterAlbedo - 0.64 * ice) / land), 0.1f, 0.85f);
                landInertia0[c] = Clamp((float)((surfaceHeatCapacity[c] - ocean * WaterInertia + 0.34 * ice) / land), 0.15f, 0.6f);
                landMoisture0[c] = Clamp((float)((surfaceMoisture[c] - ocean + 0.97 * ice) / land), 0.02f, 0.95f);
            }
        }

        private void RefreshMosaic(double cosYear, double sinYear, float oceanScale, float landScale)
        {
            int n = Mesh.CellCount;
            if (landFraction == null)
            {
                landFraction = new float[n]; seaIceShare = new float[n]; landSkinC = new float[n]; landSlabC = new float[n];
                seaSkinC = new float[n]; seaSlabC = new float[n]; mosaicStatic = new float[GpuWaveDevice.SurfaceStaticFields * n];
                surfaceTransmission = new float[n];
            }
            double water = 2e6 * Math.Exp(5 * WaterInertia) * oceanScale;
            for (int c = 0; c < n; c++)
            {
                float ocean = surfaceOcean[c];
                float share = ocean > 1e-4f ? Math.Min(1f, surfaceIce[c] / ocean) : 0f;
                double landTotal = 2e6 * Math.Exp(5 * landInertia0[c]) * landScale;
                SnowLand(c, landAlbedo0[c], Math.Min(landTotal, LandSkinCapacity(landMoisture0[c])), landTotal, out double landAlbedo, out double landSkin, out double landConductance);
                landFraction[c] = 1 - ocean; seaIceShare[c] = share;
                landSkinC[c] = (float)landSkin; landSlabC[c] = (float)(landTotal - landSkin);

                seaSkinC[c] = (float)water; seaSlabC[c] = (float)water;
                double pond = Math.Max(0, Math.Min(1, (Moisture.SurfaceIceTemperature[c] - (MeltK - PondRangeK)) / PondRangeK));
                double iceAlbedo = IceAlbedo - PondAlbedoDrop * pond;
                double target = surfaceBaseK[c] + (SeasonalSurface ? surfaceSeasonalCos[c] * cosYear + surfaceSeasonalSin[c] * sinYear : 0);
                double openTarget = OceanTargetDamping
                    ? Math.Max(FreezingK, surfaceBaseK[c] + (SeasonalSurface ? OceanSeasonalShare * (surfaceSeasonalCos[c] * cosYear + surfaceSeasonalSin[c] * sinYear) : 0))
                    : target;
                double seaTarget = openTarget;
                double thickness = SeaIceThickness == null ? 0 : SeaIceThickness[c];
                double iceConductance = IceConductivity / Math.Max(0.2, thickness);
                float[] values =
                {
                    landFraction[c], (float)landAlbedo, landSkinC[c], landSlabC[c], (float)target, (float)(1 / (LandRestoringDays * 86400)),
                    (float)WaterAlbedo, seaSkinC[c], seaSlabC[c], (float)seaTarget, (float)(1 / (SeaRestoringDays * 86400)), share,
                    surfaceLongitude[c], Mesh.CellCenterY[c], (float)landConductance, (float)iceConductance,
                    (float)iceAlbedo, (float)IceSkinCapacity, (float)(1.0 / 86400)
                };
                for (int f = 0; f < values.Length; f++) mosaicStatic[f * n + c] = values[f];
            }
            gpuWaveDevice?.InitializeSurface(mosaicStatic);
        }

        internal void ClampUnderIceOcean(int c)
        {
            if (seaIceShare == null || seaIceShare[c] <= 0 || seaSlabC[c] <= 1) return;
            double deficit = FreezingK - Moisture.SurfaceSeaDeepTemperature[c];
            if (deficit <= 0) return;
            basalGrowthJ ??= new double[Mesh.CellCount];
            basalGrowthJ[c] += deficit * seaSlabC[c] * seaIceShare[c] * (1 - landFraction[c]);
            Moisture.SurfaceSeaDeepTemperature[c] = FreezingK;
        }

        private void ApplyBasalGrowth(int c)
        {
            if (basalGrowthJ == null || basalGrowthJ[c] <= 0) return;
            double ice = SeaIceFraction[c];
            if (ice > 1e-4)
            {
                double volume = ice * SeaIceThickness[c] + basalGrowthJ[c] / (IceDensity * FusionJPerKg);
                SeaIceThickness[c] = (float)Math.Min(MaxThicknessMeters, volume / ice);
            }
            basalGrowthJ[c] = 0;
        }

        internal bool PendingUnderIceRaise;
        internal void RaiseUnderIceOceanToFreezing()
        {
            for (int c = 0; c < Mesh.CellCount; c++)
                if (surfaceOcean[c] > 0 && Moisture.SurfaceSeaDeepTemperature[c] < FreezingK) Moisture.SurfaceSeaDeepTemperature[c] = FreezingK;
            PendingUnderIceRaise = false;
        }

        internal float LandFraction(int column) => landFraction == null ? 1 - SurfaceOceanFraction(column) : landFraction[column];

        internal double SeaSkinCapacityAt(int column) => seaSkinC[column];

        internal float MosaicStatic(int field, int column) => mosaicStatic[field * Mesh.CellCount + column];

        internal float IceShareAt(int c) => seaIceShare == null ? 0f : seaIceShare[c];

        internal double SeaSurfaceMeanTemperature(int c)
        {
            double s = IceShareAt(c);
            return s <= 0 ? Moisture.SurfaceSeaTemperature[c] : s * Moisture.SurfaceIceTemperature[c] + (1 - s) * Moisture.SurfaceSeaTemperature[c];
        }

        internal void MixSurfaceTemperature(int c)
        {
            double land = LandFraction(c);
            if (land >= 1 - 1e-6)
            {
                Moisture.SurfaceSeaTemperature[c] = Moisture.SurfaceLandTemperature[c]; Moisture.SurfaceSeaDeepTemperature[c] = Moisture.SurfaceDeepTemperature[c];
                Moisture.SurfaceIceTemperature[c] = Math.Min(Moisture.SurfaceLandTemperature[c], MeltK);
            }
            double sea = SeaSurfaceMeanTemperature(c);
            if (land <= 1e-6) { Moisture.SurfaceLandTemperature[c] = sea; Moisture.SurfaceDeepTemperature[c] = Moisture.SurfaceSeaDeepTemperature[c]; }
            Moisture.SurfaceTemperature[c] = land * Moisture.SurfaceLandTemperature[c] + (1 - land) * sea;
        }

        internal double EvaporateFromSurface(int c, GlobalAtmosphereV2State state, double layerMass, double layerVapor,
            double layerPressure, double windSpeed, double dt, double latentHeat)
        {
            double ps = state.SurfacePressurePascals[c], area = Mesh.CellAreaSquareMeters[c];
            double airSurface = state.PotentialTemperatureKelvin[7 * Mesh.CellCount + c]
                * Math.Pow(ps / 100000, GlobalAtmosphereV2Constants.GasConstantDryAir / GlobalAtmosphereV2Constants.SpecificHeatDryAir);
            double q = layerVapor / layerMass, density = ps / (GlobalAtmosphereV2Constants.GasConstantDryAir * airSurface);
            double speed = Math.Max(2, Math.Min(EvaporationWindCap, 0.75 * windSpeed));
            double land = LandFraction(c), sea = 1 - land, share = seaIceShare[c];
            double leads = sea * (1 - share), iced = sea * share;
            double tl = Moisture.SurfaceLandTemperature[c], tw = Moisture.SurfaceSeaTemperature[c], ti = Moisture.SurfaceIceTemperature[c];
            double Flux(double t, double availability) => density * BulkTransfer * speed * availability * (t > airSurface ? 1.3 : 0.6)
                * Math.Max(0, MoistPhysics.Saturation(t, ps) - q);

            double fromLand = land > 1e-6 ? land * area * dt * Flux(tl, landMoisture0[c]) : 0;
            double fromLeads = leads > 1e-6 ? leads * area * dt * Flux(tw, 1) : 0;
            double fromIce = iced > 1e-6 ? iced * area * dt * Flux(ti, 0.03) : 0;
            if (latentHeat > 0)
            {
                fromLand = Math.Min(fromLand, Math.Max(0, (tl - 180) * landSkinC[c] * land * area / latentHeat));
                fromLeads = Math.Min(fromLeads, Math.Max(0, (tw - 180) * seaSkinC[c] * leads * area / latentHeat));
                fromIce = Math.Min(fromIce, Math.Max(0, (ti - 180) * IceSkinCapacity * iced * area / latentHeat));
            }
            double warmest = 0;
            if (land > 1e-6) warmest = Math.Max(warmest, tl);
            if (leads > 1e-6) warmest = Math.Max(warmest, tw);
            if (iced > 1e-6) warmest = Math.Max(warmest, ti);
            double deficit = Math.Max(0, MoistPhysics.Saturation(warmest, layerPressure) * layerMass - layerVapor);
            double total = fromLand + fromLeads + fromIce;
            if (total > deficit && total > 0) { double scale = deficit / total; fromLand *= scale; fromLeads *= scale; fromIce *= scale; total = deficit; }
            if (latentHeat > 0)
            {
                if (fromLand > 0) Moisture.SurfaceLandTemperature[c] = tl - latentHeat * fromLand / (land * area * landSkinC[c]);
                if (fromLeads > 0) Moisture.SurfaceSeaTemperature[c] = tw - latentHeat * fromLeads / (leads * area * seaSkinC[c]);
                if (fromIce > 0) Moisture.SurfaceIceTemperature[c] = ti - latentHeat * fromIce / (iced * area * IceSkinCapacity);
                MixSurfaceTemperature(c);
            }
            return total;
        }
    }
}
