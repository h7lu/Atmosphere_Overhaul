using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        [DefOf]
    public static class AtmospherePawnDefOf
    {
        public static StatDef AO_VacuumResistance;
        public static StatDef AO_AirTightness;
        public static StatDef AO_OxygenPressureMin;
        public static StatDef AO_OxygenPressureMax;
        public static StatDef AO_AirPressureMin;
        public static StatDef AO_AirPressureMax;
        public static StatDef AO_PressureChangeTolerance;
        public static StatDef AO_PressureAdaptationHalfLife;
        public static HediffDef AO_PressureAdaptation;

        static AtmospherePawnDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(AtmospherePawnDefOf));
        }
    }

    public static class PawnAtmosphere
    {
        public const float StandardOxygenHpa = 212.8f;
                public static bool TrySample(Pawn pawn, out float pressureHpa, out float oxygenHpa)
        {
            pressureHpa = 0f;
            oxygenHpa = 0f;
            if (pawn == null) return false;

            if (AtmosphereInterface.AnyPawnAirProviders && AtmosphereInterface.TryProvidedPawnAir(pawn, out pressureHpa, out oxygenHpa)) return true;
            if (!pawn.Spawned && !(pawn.ParentHolder is Pawn_CarryTracker)) return false;
            Map map = pawn.MapHeld;
            if (map == null) return false;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(map);
            LocalAtmosphereEngine engine = component?.Engine;
            if (engine == null) return false;
            IntVec3 cell = pawn.PositionHeld;
            if (!cell.InBounds(map)) return false;
            int index = map.cellIndices.CellToIndex(cell);
            if (!component.TryGetSample(index, out LocalAtmosphereSample sample)) return false;
            pressureHpa = Mathf.Max(0f, engine.AmbientSurfacePressurePa + engine.StoredPressureAt(index)) / 100f;
            oxygenHpa = pressureHpa * sample.OxygenPercent / 100f;
            return true;
        }

                public static bool TryGetBodyAir(Pawn pawn, out float bodyHpa, out float breathOxygenHpa)
        {
            bodyHpa = 0f;
            breathOxygenHpa = 0f;
            if (!TrySample(pawn, out float pressure, out float oxygen)) return false;
            BreathingGear.Effective(pawn, pressure, oxygen, out bodyHpa, out breathOxygenHpa, out _);
            return true;
        }

                public static float AdaptedPressureHpa(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null || AtmospherePawnDefOf.AO_PressureAdaptation == null) return -1f;
            Hediff_PressureAdaptation adaptation =
                pawn.health.hediffSet.GetFirstHediffOfDef(AtmospherePawnDefOf.AO_PressureAdaptation) as Hediff_PressureAdaptation;
            return adaptation != null ? adaptation.adaptedHpa : -1f;
        }
    }
}
