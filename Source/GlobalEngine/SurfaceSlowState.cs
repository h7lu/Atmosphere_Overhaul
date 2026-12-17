using System.Diagnostics;

namespace AtmosphereOverhaul.Simulation.Global.V2
{

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool SeasonalSurface = true;
        internal float OceanHeatCapacityScale = 0.2f;

        internal float LandHeatCapacityScale = 0.2f;
        internal bool PrognosticSeaIce = true;

        private const float IceAlbedoDelta = 0.64f, IceInertiaDelta = -0.34f, IceRoughnessDelta = 0.12f;
        private const double FreezingK = 271.35, AccumulatorDays = 3, FreezeOnsetK = -1;
        private const double MaxFractionRatePerDay = 0.08, MaxThicknessMeters = 4, NewIceMeters = 0.3;
        private const double IceDensity = 917, FusionJPerKg = 3.34e5, CalendarYearSeconds = 60 * 86400.0;
        private const double MeltK = 273.15, PondAlbedoDrop = 0.22, PondRangeK = 5, OceanRestoringDays = 90;

        private float[] surfaceAlbedo0, surfaceInertia0, surfaceRoughness0;
        private float[] surfaceSeasonalCos, surfaceSeasonalSin, surfaceBaseKEffective, surfaceSeasonalAnomaly;
        private float[] surfaceLongitude, surfaceOceanHeatTarget;
        internal float[] SeaIceFraction, SeaIceThickness, SeaIceAccumulator, SeaIceFractionTendency, SeaIceThicknessTendency;
        private float[][] pendingSeaIce;
        internal double LastSlowSurfaceMs;

        internal float SeaIceCover(int column)
            => SeaIceFraction == null || surfaceOcean[column] <= 1e-4f ? 0f : Math.Min(1f, SeaIceFraction[column] / surfaceOcean[column]);

        internal float SurfaceOceanFraction(int column) => surfaceOcean == null ? 0f : surfaceOcean[column];

        internal float SurfaceElevationAt(int column) => surfaceElevation == null ? 0f : surfaceElevation[column];

        internal float SurfaceSeasonalAnomaly(int column) => surfaceSeasonalAnomaly == null ? 0f : surfaceSeasonalAnomaly[column];
        internal double VanillaSurfaceTargetK(int column) => surfaceBaseK == null ? double.NaN : surfaceBaseK[column] + SurfaceSeasonalAnomaly(column);

        private void InitializeSlowSurface(AutodriveSurface source, bool[] set)
        {
            int n = Mesh.CellCount;
            surfaceAlbedo0 = new float[n]; surfaceInertia0 = new float[n]; surfaceRoughness0 = new float[n];
            surfaceSeasonalCos = new float[n]; surfaceSeasonalSin = new float[n];
            surfaceBaseKEffective = new float[n]; surfaceSeasonalAnomaly = new float[n]; surfaceOceanHeatTarget = new float[n];
            for (int c = 0; c < n; c++)
            {
                float w = source.Weight[c];
                if (w > 0 && !float.IsNaN(w) && !float.IsInfinity(w))
                { surfaceSeasonalCos[c] = source.SeasonalCos[c] / w; surfaceSeasonalSin[c] = source.SeasonalSin[c] / w; }
            }
            FillFromNeighbors(surfaceSeasonalCos, source); FillFromNeighbors(surfaceSeasonalSin, source);

            for (int c = 0; c < n; c++)
            {
                float ice = surfaceIce[c];
                surfaceAlbedo0[c] = Clamp(surfaceAlbedo[c] - IceAlbedoDelta * ice, 0.02f, 0.9f);
                surfaceInertia0[c] = Clamp(surfaceHeatCapacity[c] - IceInertiaDelta * ice, 0.1f, 1f);
                surfaceRoughness0[c] = Clamp(surfaceRoughness[c] - IceRoughnessDelta * ice, 0f, 1f);
            }
            surfaceLongitude = new float[n];
            for (int c = 0; c < n; c++) surfaceLongitude[c] = SurfaceLongitudeRadians(c);
            bool keepExisting = pendingSeaIce == null && SeaIceFraction != null && SeaIceFraction.Length == n;
            if (!keepExisting)
            {
                SeaIceFraction = new float[n]; SeaIceThickness = new float[n]; SeaIceAccumulator = new float[n];
                SeaIceFractionTendency = new float[n]; SeaIceThicknessTendency = new float[n];
            }
            if (keepExisting)
            {

                for (int c = 0; c < n; c++) SeaIceFraction[c] = Math.Min(SeaIceFraction[c], surfaceOcean[c]);
            }
            else if (pendingSeaIce != null)
            {
                Array.Copy(pendingSeaIce[0], SeaIceFraction, n); Array.Copy(pendingSeaIce[1], SeaIceThickness, n);
                Array.Copy(pendingSeaIce[2], SeaIceAccumulator, n); Array.Copy(pendingSeaIce[3], SeaIceFractionTendency, n);
                Array.Copy(pendingSeaIce[4], SeaIceThicknessTendency, n);
                for (int c = 0; c < n; c++) SeaIceFraction[c] = Math.Min(SeaIceFraction[c], surfaceOcean[c]);
                pendingSeaIce = null;
            }
            else
            {

                for (int c = 0; c < n; c++)
                {
                    SeaIceFraction[c] = Math.Min(surfaceIce[c], surfaceOcean[c]);
                    SeaIceThickness[c] = SeaIceFraction[c] > 0 ? 2f : 0f;
                }
            }
            RefreshEffectiveSurface();
        }

        private void FillFromNeighbors(float[] field, AutodriveSurface source)
        {
            int n = Mesh.CellCount;
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int c = 0; c < n; c++)
                {
                    if (source.Weight[c] > 0 || field[c] != 0) continue;
                    double sum = 0; int count = 0;
                    for (int s = Mesh.CellEdgeOffsets[c]; s < Mesh.CellEdgeOffsets[c + 1]; s++)
                    {
                        int edge = Mesh.CellEdgeIds[s]; int other = Mesh.EdgeCellA[edge] == c ? Mesh.EdgeCellB[edge] : Mesh.EdgeCellA[edge];
                        if (source.Weight[other] <= 0) continue;
                        sum += field[other]; count++;
                    }
                    if (count > 0) { field[c] = (float)(sum / count); changed = true; }
                }
                if (!changed) break;
            }
        }

        private void RefreshEffectiveSurface()
        {
            int n = Mesh.CellCount;
            double yearFraction = SurfaceClockSeconds / CalendarYearSeconds;
            yearFraction -= Math.Floor(yearFraction);
            double cosYear = Math.Cos(2 * Math.PI * yearFraction), sinYear = Math.Sin(2 * Math.PI * yearFraction);
            float oceanScale = Math.Max(1e-3f, Math.Min(1f, OceanHeatCapacityScale));
            float landScale = Math.Max(1e-3f, Math.Min(1f, LandHeatCapacityScale));
            for (int c = 0; c < n; c++)
            {
                float ice = PrognosticSeaIce ? SeaIceFraction[c] : Math.Min(surfaceIce[c], surfaceOcean[c]);
                float open = Math.Max(0f, surfaceOcean[c] - ice);
                surfaceIce[c] = ice;

                float pond = Clamp((float)((Moisture.SurfaceIceTemperature[c] - (MeltK - PondRangeK)) / PondRangeK), 0f, 1f);
                surfaceAlbedo[c] = Clamp(surfaceAlbedo0[c] + (IceAlbedoDelta - (float)PondAlbedoDrop * pond) * ice, 0.02f, 0.9f);

                float scale = open * oceanScale + (1f - open) * landScale;
                surfaceHeatCapacity[c] = Clamp(surfaceInertia0[c] + IceInertiaDelta * ice + (float)Math.Log(scale) / 5f, -0.6f, 1f);
                surfaceRoughness[c] = Clamp(surfaceRoughness0[c] + IceRoughnessDelta * ice, 0f, 1f);
                float anomaly = SeasonalSurface
                    ? (float)(surfaceSeasonalCos[c] * cosYear + surfaceSeasonalSin[c] * sinYear) : 0f;
                surfaceSeasonalAnomaly[c] = anomaly;

                float target = surfaceBaseK[c] + anomaly;
                surfaceBaseKEffective[c] = Clamp(target - ice * Math.Max(0f, target - (float)FreezingK), 180, 340);
                surfaceOceanHeatTarget[c] = Math.Max(0f, target - (float)FreezingK);
            }
            for (int e = 0; e < Mesh.EdgeCount; e++)
                surfaceEdgeDrag[e] = surfaceDragBaseFactor + surfaceRoughness[Mesh.EdgeCellA[e]] + surfaceRoughness[Mesh.EdgeCellB[e]];

            RefreshMosaic(cosYear, sinYear, oceanScale, landScale);
        }

        private static int StaggerHour(int column) => (int)(((uint)column * 2654435761u) >> 16) % 24;

        internal void UpdateSlowSurface()
        {
            if (!SurfaceCouplingEnabled || SeaIceFraction == null) return;
            var timer = Stopwatch.StartNew();
            int n = Mesh.CellCount;
            AdvectOceanHeat(3600);
            TransportOceanHeat(3600);
            if (PrognosticSeaIce)
            {
                long hour = (long)Math.Round(State.ElapsedSeconds / 3600);
                int hourOfDay = (int)(hour % 24);
                double alpha = 1 - Math.Exp(-1.0 / (24 * AccumulatorDays));
                for (int c = 0; c < n; c++)
                {
                    float ocean = surfaceOcean[c];
                    if (ocean <= 1e-4f) continue;
                    double ts = Moisture.SurfaceSeaTemperature[c];
                    SeaIceAccumulator[c] += (float)(alpha * ((ts - FreezingK) - SeaIceAccumulator[c]));
                    ApplyBasalGrowth(c);
                    RefreezeLeads(c, ocean);
                    MeltIce(c);
                    if (StaggerHour(c) == hourOfDay) EvaluateIceTendency(c, ocean);
                    ApplyIceTendency(c, ocean);
                    MixSurfaceTemperature(c);
                }
            }
            if (SnowCover) UpdateSnow();
            RefreshEffectiveSurface();
            LastSlowSurfaceMs = timer.Elapsed.TotalMilliseconds;
        }

        private void MeltIce(int c)
        {
            double ice = SeaIceFraction[c], h = SeaIceThickness[c];
            if (ice <= 0 || h <= 0) return;
            double sea = surfaceOcean[c], water = SeaSkinCapacityAt(c), perMeter = IceDensity * FusionJPerKg;
            double ti = Moisture.SurfaceIceTemperature[c], td = Moisture.SurfaceSeaDeepTemperature[c], tw = Moisture.SurfaceSeaTemperature[c];
            double fromTop = Math.Max(0, ti - MeltK) * IceSkinCapacity * ice;
            double fromBase = Math.Max(0, td - FreezingK) * water * ice;
            double fromLeads = Math.Max(0, tw - FreezingK) * water * Math.Max(0, sea - ice);
            double top = fromTop + fromBase + fromLeads;
            float oceanScale = Math.Max(1e-3f, Math.Min(1f, OceanHeatCapacityScale));
            double openWaterCapacity = 2e6 * Math.Exp(5 * surfaceInertia0[c]) * oceanScale;
            double basal = ice * surfaceOceanHeatTarget[c] * openWaterCapacity / (OceanRestoringDays * 86400) * 3600;
            double available = top + basal, volume = ice * h;
            if (available <= 0) return;
            double used = Math.Min(available, volume * perMeter);
            double remaining = volume - used / perMeter;
            if (top > 0)
            {

                double share = Math.Min(1, used / top);
                ti -= share * Math.Max(0, ti - MeltK); td -= share * Math.Max(0, td - FreezingK); tw -= share * Math.Max(0, tw - FreezingK);
                Moisture.SurfaceIceTemperature[c] = ti; Moisture.SurfaceSeaDeepTemperature[c] = td; Moisture.SurfaceSeaTemperature[c] = tw;
            }
            double newIce, newH;
            if (remaining <= 1e-6) { newIce = 0; newH = 0; }
            else
            {
                double scale = Math.Sqrt(remaining / volume);
                newIce = ice * scale; newH = h * scale;
                if (newH < 0.05 || newIce < 1e-4) { newIce = 0; newH = 0; }
            }

            double leadsBefore = Math.Max(0, sea - ice), leadsAfter = Math.Max(0, sea - newIce);
            if (leadsAfter > 1e-9 && newIce < ice)
                Moisture.SurfaceSeaTemperature[c] = (leadsBefore * Moisture.SurfaceSeaTemperature[c] + (ice - newIce) * Moisture.SurfaceSeaDeepTemperature[c]) / leadsAfter;
            SeaIceFraction[c] = (float)newIce; SeaIceThickness[c] = (float)newH;
        }

        internal bool HasPendingIce(int c) => pendingSeaIce != null && pendingSeaIce[0][c] > 0;
        private void RefreezeLeads(int c, float ocean)
        {
            double ice = SeaIceFraction[c], h = SeaIceThickness[c];
            double leads = Math.Max(0, ocean - ice), tw = Moisture.SurfaceSeaTemperature[c];
            if (ice <= 0 || leads <= 1e-6 || tw >= FreezingK) return;
            double perMeter = IceDensity * FusionJPerKg, cold = (FreezingK - tw) * SeaSkinCapacityAt(c) * leads;
            double grown = Math.Min(leads, cold / (perMeter * NewIceMeters));
            double newIce = ice + grown;
            SeaIceThickness[c] = (float)Math.Min(MaxThicknessMeters, (ice * h + grown * NewIceMeters) / newIce);
            Moisture.SurfaceSeaDeepTemperature[c] = (ice * Moisture.SurfaceSeaDeepTemperature[c] + grown * FreezingK) / newIce;
            Moisture.SurfaceIceTemperature[c] = (ice * Moisture.SurfaceIceTemperature[c] + grown * FreezingK) / newIce;
            SeaIceFraction[c] = (float)newIce;

            double used = grown * perMeter * NewIceMeters;
            double leftLeads = leads - grown;
            Moisture.SurfaceSeaTemperature[c] = leftLeads > 1e-9 ? FreezingK - (cold - used) / (SeaSkinCapacityAt(c) * leftLeads) : FreezingK;
        }

        private void EvaluateIceTendency(int c, float ocean)
        {
            double a = SeaIceAccumulator[c], ice = SeaIceFraction[c], h = SeaIceThickness[c];
            double dFraction = 0, dThickness = 0;
            if (a < FreezeOnsetK)
            {
                double cold = FreezeOnsetK - a;
                dFraction = Math.Min(MaxFractionRatePerDay, 0.02 * cold);
                dThickness = ice > 0 ? Math.Min(0.3, 0.01 * cold / Math.Max(h, 0.3)) : 0;
            }
            SeaIceFractionTendency[c] = (float)dFraction; SeaIceThicknessTendency[c] = (float)dThickness;
        }

        private void ApplyIceTendency(int c, float ocean)
        {
            double ice = SeaIceFraction[c], h = SeaIceThickness[c];
            double dFraction = SeaIceFractionTendency[c] / 24.0, dThickness = SeaIceThicknessTendency[c] / 24.0;
            if (dFraction == 0 && dThickness == 0) return;

            double leads = Math.Max(0, ocean - ice), capacity = leads * SeaSkinCapacityAt(c), perMeter = IceDensity * FusionJPerKg;
            double tw = Moisture.SurfaceSeaTemperature[c];
            double newIce = Math.Max(0, Math.Min(ocean, ice + dFraction)), newH = h;
            if (newIce > ice && capacity > 0)
            {
                double maximumArea = Math.Max(0, FreezingK - tw) * capacity / (perMeter * NewIceMeters);
                newIce = Math.Min(newIce, ice + maximumArea);
                double grown = newIce - ice;
                if (grown > 0)
                {
                    newH = (ice * h + grown * NewIceMeters) / newIce;
                    tw += perMeter * grown * NewIceMeters / capacity;
                    Moisture.SurfaceSeaDeepTemperature[c] = (ice * Moisture.SurfaceSeaDeepTemperature[c] + grown * tw) / newIce;
                    Moisture.SurfaceIceTemperature[c] = (ice * Moisture.SurfaceIceTemperature[c] + grown * FreezingK) / newIce;
                }
            }
            else newIce = Math.Min(newIce, ice);
            newH = Math.Max(0, Math.Min(MaxThicknessMeters, newH + dThickness));
            if (newH < 0.05 || newIce < 1e-4) { newIce = 0; newH = 0; }
            SeaIceFraction[c] = (float)newIce; SeaIceThickness[c] = (float)newH;
            Moisture.SurfaceSeaTemperature[c] = Math.Max(180, Math.Min(340, tw));
        }

        internal void WriteSlowSurface(BinaryWriter w)
        {
            bool present = SeaIceFraction != null;
            w.Write(present);
            if (!present) return;
            AutodriveCheckpoint.WriteArray(w, SeaIceFraction); AutodriveCheckpoint.WriteArray(w, SeaIceThickness);
            AutodriveCheckpoint.WriteArray(w, SeaIceAccumulator); AutodriveCheckpoint.WriteArray(w, SeaIceFractionTendency);
            AutodriveCheckpoint.WriteArray(w, SeaIceThicknessTendency);
        }

        internal void ReadSlowSurface(BinaryReader r)
        {
            if (!r.ReadBoolean()) return;
            int n = Mesh.CellCount;
            var fields = new float[5][];
            for (int i = 0; i < 5; i++)
            {
                fields[i] = new float[n]; AutodriveCheckpoint.ReadArray(r, fields[i]);
                foreach (float v in fields[i])
                    if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Invalid checkpoint sea ice.");
            }
            pendingSeaIce = fields;
        }
    }
}
