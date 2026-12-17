using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public static class GlobalAtmosphereInterface
    {
        public static bool TryGetSample(Map map, out GlobalAtmosphereSample sample)
        {
            return TryGetSample(map, CurrentGameTick, out sample);
        }

        public static bool TryGetSample(Map map, int gameTick, out GlobalAtmosphereSample sample)
        {
            if (map == null || !map.Tile.Valid)
            {
                sample = default(GlobalAtmosphereSample);
                return false;
            }

            return TryGetSample(map.Tile, gameTick, out sample);
        }

        public static bool TryGetSample(PlanetTile tile, out GlobalAtmosphereSample sample)
        {
            return TryGetSample(tile, CurrentGameTick, out sample);
        }

        public static bool TryGetSample(PlanetTile tile, int gameTick, out GlobalAtmosphereSample sample)
        {
            if (!tile.Valid)
            {
                sample = default(GlobalAtmosphereSample);
                return false;
            }

            GlobalAtmosphereWorldComponent component = GlobalAtmosphereWorldComponent.Current;
            if (component == null || component.Reader == null)
            {
                sample = default(GlobalAtmosphereSample);
                return false;
            }

            return component.Reader.TrySampleTile(gameTick, tile.tileId, out sample);
        }

        private static int CurrentGameTick
        {
            get { return Find.TickManager != null ? Find.TickManager.TicksGame : 0; }
        }
    }
}
