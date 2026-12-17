using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation.Patches
{
    public static class TemporalPatchSubstepSchedule
    {
        public static int[] Build(int elapsedTicks, int nominalTicks)
        {
            if (elapsedTicks <= 0) return new int[0];
            if (nominalTicks != 3 && nominalTicks != 6 && nominalTicks != 12)
                throw new ArgumentOutOfRangeException("nominalTicks", "Patch cadence must be 3, 6, or 12 ticks.");

            List<int> result = new List<int>(elapsedTicks / nominalTicks + 1);
            int remaining = elapsedTicks;
            while (remaining >= nominalTicks)
            {
                result.Add(nominalTicks);
                remaining -= nominalTicks;
            }
            if (remaining > 0) result.Add(remaining);
            return result.ToArray();
        }

        public static void Validate(int elapsedTicks, int nominalTicks, int[] schedule)
        {
            if (schedule == null) throw new ArgumentNullException("schedule");
            int total = 0;
            for (int i = 0; i < schedule.Length; i++)
            {
                if (schedule[i] <= 0 || schedule[i] > nominalTicks)
                    throw new InvalidOperationException("Invalid temporal patch substep.");
                total += schedule[i];
            }
            if (total != elapsedTicks) throw new InvalidOperationException("Temporal patch schedule does not end on the synchronization tick.");
        }
    }
}
