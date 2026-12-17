namespace AtmosphereOverhaul.Simulation
{
    internal enum ExperimentalDuctSolverMode
    {
        Legacy = 0, RhsOnly = 1
    }

    public sealed partial class LocalAtmosphereEngine
    {
        private bool HasActiveDuctCoupling()
        {
            DuctNetwork net = Ducts;
            if (net == null || !net.Prepared) return false;
            for (int g = 0; g < net.Grilles.Length; g++)
                if (net.GrilleComponent[g] >= 0 && net.GrilleIsOpen(g)) return true;
            return false;
        }
    }
}
