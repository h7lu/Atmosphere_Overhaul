using System;

namespace AtmosphereOverhaul.Simulation.Burst
{
    // Keep the generated dispatch API while RimWorld 1.7 uses the managed solver.
    public static class BurstBackend
    {
        public static bool Available => false;
        public static volatile bool Enabled = true;
        public static string Status { get; private set; } = "Not initialized";
        public static int WorkerLimit { get; set; } = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
        public static int MinimumCellsPerWorker { get; set; } = 8192;

        public static bool Initialize(string modRoot)
        {
            Status = "RimWorld 1.7: managed solver";
            return false;
        }

        public static void Execute(int operation, IntPtr context, int start, int end, int cellsPerItem)
        {
            throw new PlatformNotSupportedException(Status);
        }
    }
}
