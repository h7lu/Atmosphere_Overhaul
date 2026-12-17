using AtmosphereOverhaul.RimWorld;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public class GasTankPriceExtension : DefModExtension
    {
        public float orbitMarketValue = -1f;
    }

    public class StatPart_OrbitGasPrice : StatPart
    {
        private static float OrbitValue(StatRequest req)
        {
            GasTankPriceExtension ext = (req.Def as ThingDef)?.GetModExtension<GasTankPriceExtension>();
            if (ext == null || ext.orbitMarketValue < 0f) return -1f;
            Map map = null;
            if (TradeSession.Active && TradeSession.playerNegotiator != null) map = TradeSession.playerNegotiator.MapHeld;
            else if (req.HasThing) map = req.Thing.MapHeld;
            return map != null && VacuumEnvironment.IsVacuumMap(map) ? ext.orbitMarketValue : -1f;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            float orbit = OrbitValue(req);
            if (orbit >= 0f) val = orbit;
        }

        public override string ExplanationPart(StatRequest req)
        {
            float orbit = OrbitValue(req);
            return orbit >= 0f ? "AO_StatPart_OrbitGasPrice".Translate(orbit.ToString("F0")).Resolve() : null;
        }
    }
}
