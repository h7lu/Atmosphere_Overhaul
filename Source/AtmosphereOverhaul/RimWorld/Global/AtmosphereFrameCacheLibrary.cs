extern alias Perf81;
using System;
using System.Collections.Generic;
using System.IO;
using AtmosphereOverhaul.Simulation.Global;
using Verse;
using AtmosphereFrameCache = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AtmosphereFrameCache;
using AutodriveSurfaceTiles = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveSurfaceTiles;
using AutodriveSession = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveSession;
using AutodriveMode = Perf81::AtmosphereOverhaul.Simulation.Global.V2.AutodriveMode;

namespace AtmosphereOverhaul.RimWorld.Global
{
        public static class AtmosphereFrameCacheLibrary
    {
        public const int SpinUpHours = 5;

        public static IEnumerable<string> Directories()
        {
            string root = GpuAutodriveGlobalClimateEngine.ModRoot ?? "";
            yield return Path.Combine(root, "Atmospheres");
        }

                public static byte[] TryBuildStartCheckpoint(GlobalClimateTileCache cache, int targetFrameTick, double latentHeatingFactor,
            float surfaceDragFactor, out string report)
        {
            report = null;
            if (cache == null || cache.TileCount == 0) return null;
            AutodriveSurfaceTiles tiles = SurfaceTiles(cache);
            AtmosphereFrameCache.Features(tiles, out double landFraction, out double landTemperature, out double landMoisture);
            double calendarDay = GlobalSolarUtility.ClimateSecondsForGameTick(targetFrameTick) / 86400.0 % 60;
            string bestPath = null; double bestDistance = double.MaxValue; AtmosphereFrameCache bestHeader = null; int candidates = 0;
            foreach (string directory in Directories())
            {
                if (!Directory.Exists(directory)) continue;
                foreach (string path in Directory.GetFiles(directory, "*" + AtmosphereFrameCache.Extension))
                {
                    try
                    {
                        AtmosphereFrameCache header = AtmosphereFrameCache.Load(path, manifestOnly: true);
                        if (header.Get("frequency") != "81") continue;
                        candidates++;
                        double distance = header.Distance(landFraction, landTemperature, landMoisture, calendarDay);
                        if (distance < bestDistance) { bestDistance = distance; bestPath = path; bestHeader = header; }
                    }
                    catch (Exception ex) { Log.Warning("[AtmosphereOverhaul] Skipping unreadable atmosphere file " + path + ": " + ex.Message); }
                }
            }
            string world = "land " + (landFraction * 100).ToString("F1") + "%, land temperature " + landTemperature.ToString("F1")
                + " C, moisture " + landMoisture.ToString("F2") + ", calendar day " + calendarDay.ToString("F1");
            if (bestPath == null) { report = "no shipped atmosphere found (" + world + "); starting from rest."; return null; }
            try
            {
                AtmosphereFrameCache package = AtmosphereFrameCache.Load(bestPath);
                byte[] checkpoint = package.InjectInto(tiles, targetFrameTick, GlobalClimateConstants.TicksPerHour, SpinUpHours,
                    tick => GlobalSolarUtility.ClimateSecondsForGameTick(tick), latentHeatingFactor, surfaceDragFactor);
                report = "started from '" + package.Get("name") + "' (" + Path.GetFileName(bestPath) + ", 1 of " + candidates
                    + ", distance " + bestDistance.ToString("F2") + "; package land " + (package.GetNumber("landFraction", 0) * 100).ToString("F1")
                    + "%, " + package.GetNumber("landTemperatureC", 0).ToString("F1") + " C; this world " + world + "), " + SpinUpHours
                    + " h spin-up.";
                return checkpoint;
            }
            catch (Exception ex)
            {
                report = "could not inject " + Path.GetFileName(bestPath) + " (" + ex.Message + "); starting from rest.";
                return null;
            }
        }

                public static byte[] TryBuildAdaptedCheckpoint(GlobalClimateTileCache cache, byte[] savedCheckpoint, int targetFrameTick,
            double latentHeatingFactor, float surfaceDragFactor, out string report)
        {
            report = null;
            if (cache == null || cache.TileCount == 0 || savedCheckpoint == null) return null;
            try
            {
                AutodriveSurfaceTiles tiles = SurfaceTiles(cache);
                AtmosphereFrameCache package;
                using (var session = new AutodriveSession(81, null, AutodriveMode.BoundedThermal, 0, savedCheckpoint, false,
                    latentHeatingFactor, surfaceDragFactor))
                {
                    session.ConfigureSurface(tiles, false);
                    package = AtmosphereFrameCache.FromSession(session, tiles, "saved atmosphere");
                }
                byte[] checkpoint = package.InjectInto(tiles, targetFrameTick, GlobalClimateConstants.TicksPerHour, SpinUpHours,
                    tick => GlobalSolarUtility.ClimateSecondsForGameTick(tick), latentHeatingFactor, surfaceDragFactor);
                report = "adapted the stored atmosphere of this save to the present day, " + SpinUpHours + " h spin-up.";
                return checkpoint;
            }
            catch (Exception ex)
            {
                report = "could not adapt the stored atmosphere (" + ex.Message + "); using a shipped one.";
                return null;
            }
        }

        internal static AutodriveSurfaceTiles SurfaceTiles(GlobalClimateTileCache cache)
            => new AutodriveSurfaceTiles(
                (float[])cache.LatitudeRadians.Clone(), (float[])cache.LongitudeRadians.Clone(),
                (float[])cache.BaseTemperature.Clone(), (float[])cache.OceanCurrentHeat.Clone(),
                (float[])cache.Albedo.Clone(), (float[])cache.HeatCapacity.Clone(),
                (float[])cache.SurfaceFriction.Clone(), (float[])cache.EvaporationBase.Clone(),
                (bool[])cache.UnderlyingOcean.Clone(), (float[])cache.PhysicsSeaIceFraction.Clone(),
                (float[])cache.AerodynamicElevation.Clone())
            {
                SeasonalCos = (float[])cache.SeasonalCos?.Clone(), SeasonalSin = (float[])cache.SeasonalSin?.Clone()
            };
    }
}
