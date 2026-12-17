using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public static partial class AtmosphereInterface
    {
                public static AtmosphereAirMoverHandle RegisterAirMover(Map map, Thing owner, string key,
            IntVec3 inlet, IntVec3 outlet, AtmosphereAirMoverSettings settings, float activeTicks)
        {
            if (map == null || owner == null || !owner.Spawned || owner.Destroyed || owner.Map != map
                || string.IsNullOrEmpty(key) || !settings.Valid || inlet == outlet
                || float.IsNaN(activeTicks) || float.IsInfinity(activeTicks) || (activeTicks < 0f && activeTicks != -1f)
                || !inlet.InBounds(map) || !outlet.InBounds(map)) return AtmosphereAirMoverHandle.Invalid;
            AtmosphereMapComponent c = Component(map);
            return c != null ? c.RegisterAirMover(owner, key, inlet, outlet, settings, activeTicks)
                : AtmosphereAirMoverHandle.Invalid;
        }

        public static int UnregisterAirMovers(Map map, Thing owner)
        {
            AtmosphereMapComponent c = map != null && owner != null ? Component(map) : null;
            return c != null ? c.UnregisterAirMovers(owner) : 0;
        }
    }
}
