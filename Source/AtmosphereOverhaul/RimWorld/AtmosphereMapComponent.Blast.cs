using System.Collections.Generic;
using AtmosphereOverhaul.Pawns;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {

        private readonly Dictionary<Pawn, float> blastPeakKPa = new Dictionary<Pawn, float>();
        private readonly List<Pawn> blastScratch = new List<Pawn>();

        public bool TryGetBlastPressureKPa(IntVec3 cell, out float kpa)
        {
            kpa = 0f;
            if (!acousticLayer.Active || !cell.InBounds(map)) return false;
            kpa = acousticLayer.PressureKPaAt(map.cellIndices.CellToIndex(cell));
            return true;
        }

        private void TrackBlastExposure(int currentTick)
        {
            if (acousticLayer.Active)
            {
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (!BlastInjury.CanBeInjured(pawn)) continue;
                    float kpa = acousticLayer.PressureKPaAt(map.cellIndices.CellToIndex(pawn.Position));
                    float minimum = BlastInjury.MinimumKPa(pawn);
                    bool known = blastPeakKPa.TryGetValue(pawn, out float state);
                    if (!known)
                    {
                        if (kpa >= minimum) blastPeakKPa[pawn] = kpa;
                        continue;
                    }
                    if (state < 0f)
                    {
                        if (kpa > -state * 1.5f) blastPeakKPa[pawn] = kpa;
                        continue;
                    }
                    if (kpa > state) blastPeakKPa[pawn] = kpa;
                    else if (kpa < 0.5f * state)
                    {
                        BlastInjury.Apply(pawn, state, pawn.thingIDNumber ^ currentTick);
                        blastPeakKPa[pawn] = -state;
                    }
                }
                return;
            }

            if (blastPeakKPa.Count == 0) return;
            blastScratch.Clear();
            foreach (KeyValuePair<Pawn, float> entry in blastPeakKPa)
                if (entry.Value > 0f) blastScratch.Add(entry.Key);
            for (int i = 0; i < blastScratch.Count; i++)
            {
                Pawn pawn = blastScratch[i];
                if (pawn != null && pawn.Spawned && pawn.Map == map)
                    BlastInjury.Apply(pawn, blastPeakKPa[pawn], pawn.thingIDNumber ^ currentTick);
            }
            blastScratch.Clear();
            blastPeakKPa.Clear();
        }
    }
}
