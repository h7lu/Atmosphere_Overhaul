using AtmosphereOverhaul.Simulation;
using Verse;

namespace AtmosphereOverhaul.Gases
{
    public sealed class AtmosphereGasWorkerContext
    {
        public Map Map;
        public AtmosphereGasManager Manager;
        public LocalAtmosphereEngine Engine;
        public int CurrentTick;
    }
}
