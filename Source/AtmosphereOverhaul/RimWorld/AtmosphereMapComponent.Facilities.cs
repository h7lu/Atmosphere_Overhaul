using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {
        private const int FacilityRiskStaleTicks = 600;
        private float[] facilityRisk;
        private int[] facilityRiskTick;

        internal void SetFacilityRisk(Thing thing, float riskPerHour)
        {
            if (map == null || thing == null) return;
            int size = map.cellIndices.NumGridCells;
            if (facilityRisk == null || facilityRisk.Length != size)
            {
                facilityRisk = new float[size];
                facilityRiskTick = new int[size];
                for (int i = 0; i < size; i++) facilityRiskTick[i] = int.MinValue / 2;
            }
            int tick = Find.TickManager.TicksGame;
            foreach (IntVec3 c in thing.OccupiedRect())
            {
                if (!c.InBounds(map)) continue;
                int i = map.cellIndices.CellToIndex(c);
                facilityRisk[i] = Mathf.Clamp01(riskPerHour);
                facilityRiskTick[i] = tick;
            }
        }

                private float FacilityRiskAt(int index, int tick)
        {
            if (facilityRisk == null || (uint)index >= (uint)facilityRisk.Length) return -1f;
            return tick - facilityRiskTick[index] <= FacilityRiskStaleTicks ? facilityRisk[index] : -1f;
        }
    }
}
