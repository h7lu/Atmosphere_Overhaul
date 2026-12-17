namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal static class SolverExecutionGate
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        internal static IDisposable Enter(CancellationToken cancellation)
        { Gate.Wait(cancellation); return new Lease(); }
        private sealed class Lease : IDisposable
        {
            private bool released;
            public void Dispose() { if (!released) { released = true; Gate.Release(); } }
        }
    }
}
