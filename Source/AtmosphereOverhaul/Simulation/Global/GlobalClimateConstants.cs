namespace AtmosphereOverhaul.Simulation.Global
{
    public static class GlobalClimateConstants
    {
        public const int GlobalFrameIntervalTicks = TicksPerHour;
        public const int ForecastLeadFrames = 24;

        public const int TicksPerHour = 2500;

        public static int FrameStartTick(int tick)
        {
            if (tick <= 0)
            {
                return 0;
            }

            return tick - tick % GlobalFrameIntervalTicks;
        }

        public static int FrameIndexForTick(int tick)
        {
            return FrameStartTick(tick) / GlobalFrameIntervalTicks;
        }
    }
}
