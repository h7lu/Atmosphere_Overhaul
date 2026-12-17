extern alias Perf81;
using AtmosphereOverhaul.Simulation.Global;
using Perf81Cyclone = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveCyclone;

namespace AtmosphereOverhaul.RimWorld.Global
{

    public sealed partial class GlobalAtmosphereWorldComponent
    {

        public bool DebugSeedTropicalCyclone(int tileId, float maximumWindMps, bool immediate, out string message)
        {
            EnsureInitialized();
            GlobalClimateTileCache cache = scheduler.TileCache;
            GlobalAtmosphereFrame published = scheduler.PublishedFrame;
            if (cache == null || tileId < 0 || tileId >= cache.TileCount) { message = "No climate tile under the cursor."; return false; }
            if (published == null || published.EngineMode != GlobalClimateEngineMode.GpuAutodrive || published.EngineCheckpoint == null)
            { message = "Tropical cyclones need the running GPU climate engine with a published frame."; return false; }
            float latitude = cache.LatitudeRadians[tileId] * UnityEngine.Mathf.Rad2Deg, longitude = cache.LongitudeRadians[tileId] * UnityEngine.Mathf.Rad2Deg;
            CellInputs.AddCycloneSeed(latitude, longitude, maximumWindMps, immediate ? published.EngineSimulationTick : -1);
            if (immediate && scheduler.RestoreCurrentFrame(published))
            {
                reader.SetPublishedFrame(scheduler.PublishedFrame, true);
                EnqueueAtmosphereWorldOverlayLayersDirty();
            }
            message = "Tropical cyclone (" + maximumWindMps.ToString("F0") + " m/s) seeded at " + latitude.ToString("F1") + ", " + longitude.ToString("F1")
                + (immediate ? "; forecast recomputed from the displayed hour." : "; it enters after the cached forecast.");
            return true;
        }

        public bool DebugChooseCycloneSite(out int tileId, out string report)
        {
            EnsureInitialized();
            tileId = -1;
            GlobalClimateTileCache cache = scheduler.TileCache;
            GlobalAtmosphereFrame frame = scheduler.PublishedFrame;
            if (cache == null || frame == null || !frame.HasLayerData || frame.TileCount != cache.TileCount)
            { report = "No published weather frame to choose a site from."; return false; }
            int n = cache.TileCount;
            const double earthKm = 6371;
            var earlier = CellInputs.CycloneSeedSites();
            double Sst(int t) => GlobalQuantization.DecodeLowerTemperature(frame.GroundTemperature[t]);
            double Rh(int t) => 0.5 * (GlobalQuantization.DecodeHumidity01(frame.LayerHumidity[3 * n + t]) + GlobalQuantization.DecodeHumidity01(frame.LayerHumidity[4 * n + t]));
            double East(int layer, int t) => GlobalQuantization.DecodeWind(frame.LayerWindEast[layer * n + t]);
            double North(int layer, int t) => GlobalQuantization.DecodeWind(frame.LayerWindNorth[layer * n + t]);
            double Km(double la1, double lo1, double la2, double lo2)
                => System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, System.Math.Sin(la1) * System.Math.Sin(la2) + System.Math.Cos(la1) * System.Math.Cos(la2) * System.Math.Cos(lo2 - lo1)))) * earthKm;

            var stage1 = new System.Collections.Generic.List<(int tile, double score)>();
            for (int t = 0; t < n; t += 3)
            {
                double lat = System.Math.Abs(cache.LatitudeRadians[t]) * 180 / System.Math.PI;
                if (lat < 10 || lat > 20 || !cache.UnderlyingOcean[t]) continue;
                double sst = Sst(t);
                if (sst < 27 || sst > 31.5) continue;
                double rh = Rh(t); if (rh < 0.4) continue;
                double du = East(1, t) - East(6, t), dv = North(1, t) - North(6, t);
                stage1.Add((t, Perf81Cyclone.PotentialIntensityMps(sst + 273.15, System.Math.Sqrt(du * du + dv * dv), rh, 1)));
            }
            stage1.Sort((a, b) => b.score.CompareTo(a.score));
            var px = new float[n]; var py = new float[n]; var pz = new float[n];
            for (int t = 0; t < n; t++)
            {
                double la = cache.LatitudeRadians[t], lo = cache.LongitudeRadians[t];
                px[t] = (float)(System.Math.Cos(la) * System.Math.Cos(lo)); py[t] = (float)System.Math.Sin(la); pz[t] = (float)(System.Math.Cos(la) * System.Math.Sin(lo));
            }
            double bestScore = -1, bestSst = 0, bestShear = 0, bestRh = 0, bestOcean = 0; int evaluated = 0;
            foreach (var (candidate, _) in stage1)
            {
                if (evaluated >= 60) break;
                double la0 = cache.LatitudeRadians[candidate], lo0 = cache.LongitudeRadians[candidate];
                bool near = false;
                foreach (var (la, lo) in earlier) if (Km(la0, lo0, la * System.Math.PI / 180, lo * System.Math.PI / 180) < 2500) { near = true; break; }
                if (near) continue;
                evaluated++;
                double cx = System.Math.Cos(la0) * System.Math.Cos(lo0), cy = System.Math.Sin(la0), cz = System.Math.Cos(la0) * System.Math.Sin(lo0);
                double cosLimit = System.Math.Cos(800 / earthKm);
                double upE = 0, upN = 0, loE = 0, loN = 0, shearCount = 0, rh = 0, rhCount = 0, ocean = 0, oceanCount = 0, sst = 0, sstCount = 0;
                for (int t = 0; t < n; t++)
                {
                    double dot = px[t] * cx + py[t] * cy + pz[t] * cz;
                    if (dot < cosLimit) continue;
                    double km = System.Math.Acos(System.Math.Min(1, dot)) * earthKm;
                    if (km >= 200) { upE += East(1, t); upN += North(1, t); loE += East(6, t); loN += North(6, t); shearCount++; }
                    if (km >= 150 && km <= 500) { rh += Rh(t); rhCount++; }
                    if (km <= 300) { ocean += cache.UnderlyingOcean[t] ? 1 : 0; oceanCount++; }
                    if (km <= 150 && cache.UnderlyingOcean[t]) { sst += Sst(t); sstCount++; }
                }
                if (shearCount == 0 || rhCount == 0 || oceanCount == 0 || sstCount == 0) continue;
                double oceanFraction = ocean / oceanCount; if (oceanFraction < 0.9) continue;
                double shear = System.Math.Sqrt(System.Math.Pow((upE - loE) / shearCount, 2) + System.Math.Pow((upN - loN) / shearCount, 2));
                double meanRh = rh / rhCount, meanSst = sst / sstCount;
                double score = Perf81Cyclone.PotentialIntensityMps(meanSst + 273.15, shear, meanRh, oceanFraction);

                score -= 0.01 * shear;
                if (score > bestScore) { bestScore = score; tileId = candidate; bestSst = meanSst; bestShear = shear; bestRh = meanRh; bestOcean = oceanFraction; }
            }
            if (tileId < 0) { report = "No suitable tropical ocean site found (10-20 deg, SST 27-31.5 C, 90% ocean, away from earlier seeds)."; return false; }
            report = "site " + (cache.LatitudeRadians[tileId] * 180 / System.Math.PI).ToString("F1") + ", " + (cache.LongitudeRadians[tileId] * 180 / System.Math.PI).ToString("F1")
                + ": SST " + bestSst.ToString("F1") + " C, shear " + bestShear.ToString("F1") + " m/s, mid-level RH " + bestRh.ToString("F2")
                + ", potential " + (bestScore + 0.01 * bestShear).ToString("F0") + " m/s (" + stage1.Count + " candidate tiles)";
            return true;
        }
    }
}
