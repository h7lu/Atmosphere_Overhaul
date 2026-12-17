using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{

    public sealed partial class GlobalAtmosphereWorldComponent
    {

        public const float HeaterKelvinPerHour = 5f;
        public const float HeaterRangeTiles = 1f;
        internal const string HeaterHandlePrefix = "AO.AtmosphericHeater.";

        private const int HeaterSyncIntervalTicks = 250;
        private static ThingDef heaterDef;
        private static bool heaterDefResolved;

        private static float HeaterRadiusRadians()
        {
            PlanetLayer surface = Find.WorldGrid.Surface;
            return System.Math.Max(1e-6f, HeaterRangeTiles * surface.AverageTileSize / surface.Radius);
        }

        private static GlobalAtmosphereCellEffect HeaterEffect(float kelvinPerHour, float targetCelsius)
        {
            GlobalAtmosphereCellEffect effect = GlobalAtmosphereCellEffect.Heater(kelvinPerHour, targetCelsius);
            effect.RadiusRadians = HeaterRadiusRadians();
            return effect;
        }

        internal static bool TryGetFrameOutdoorTemperature(PlanetTile tile, out float celsius)
        {
            celsius = 0;
            GlobalForecastReader frames = owner?.reader;
            if (frames == null || !tile.Valid || Find.WorldGrid == null || tile.Layer != Find.WorldGrid.Surface) return false;
            return frames.TryGetLowerTemperature(Find.TickManager != null ? Find.TickManager.TicksGame : 0, tile.tileId, out celsius);
        }

        internal static bool FrameDrivesOutdoorTemperature => owner?.reader?.PublishedFrame != null;

        private void SyncAtmosphericHeaters(int gameTick)
        {
            if (gameTick % HeaterSyncIntervalTicks != 0 || !ModsConfig.AnomalyActive || Find.Maps == null) return;
            if (!heaterDefResolved) { heaterDef = DefDatabase<ThingDef>.GetNamedSilentFail("AtmosphericHeater"); heaterDefResolved = true; }
            if (heaterDef == null || scheduler?.ActiveEngineMode != GlobalClimateEngineMode.GpuAutodrive) return;
            var live = new HashSet<string>();
            foreach (Map map in Find.Maps)
            {
                if (map == null || !map.Tile.Valid || map.Tile.Layer != Find.WorldGrid.Surface) continue;
                int working = 0; float target = 21f; bool hasTarget = false;
                foreach (Building building in map.listerBuildings.AllBuildingsColonistOfDef(heaterDef))
                {
                    var control = building.TryGetComp<CompTempControl>();
                    if (control != null && !hasTarget) { target = control.TargetTemperature; hasTarget = true; }
                    var power = building.TryGetComp<CompPowerTrader>(); var fuel = building.TryGetComp<CompRefuelable>();
                    if ((power == null || power.PowerOn) && (fuel == null || fuel.HasFuel)) working++;
                }
                string handle = HeaterHandlePrefix + map.uniqueID;
                float rate = working * HeaterKelvinPerHour;
                if (working > 0) live.Add(handle);
                if (CellInputs.HeaterUnchanged(handle, map.Tile.tileId, rate, working > 0 ? target : float.NaN, HeaterRadiusRadians())) continue;
                if (working > 0) CellInputs.SetAutomatic(handle, map.Tile.tileId, HeaterEffect(rate, target));
                else CellInputs.RemoveAutomatic(handle);
            }

            foreach (string handle in CellInputs.HandlesWithPrefix(HeaterHandlePrefix))
                if (!live.Contains(handle)) CellInputs.RemoveAutomatic(handle);
        }
    }
}
