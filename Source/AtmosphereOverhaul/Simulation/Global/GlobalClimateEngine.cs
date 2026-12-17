namespace AtmosphereOverhaul.Simulation.Global
{
    public enum GlobalClimateEngineMode
    {
        Performative,
        Physical,
        GpuAutodrive
    }

    public interface IGlobalClimateWorkspace : System.IDisposable
    {
        void Cancel();
    }

    public interface IGlobalClimateEngine
    {
        GlobalClimateEngineMode Mode { get; }

        object CreateWorkspace();

        void FillFrame(
            GlobalClimateTileCache cache,
            GlobalAtmosphereFrame frame,
            GlobalAtmosphereFrame previousFrame,
            object workspace);
    }

        public static class GlobalClimateEngineRegistry
    {
        private static readonly IGlobalClimateEngine Autodrive = new GpuAutodriveGlobalClimateEngine();

        public static IGlobalClimateEngine Configured(int frameTick)
        {
            return Autodrive;
        }
    }
}
