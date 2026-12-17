using AtmosphereOverhaul.Simulation.Global;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{

    public sealed partial class GlobalAtmosphereWorldComponent
    {

        private bool AdaptSavedFrame()
        {
            GlobalAtmosphereFrameSnapshot snapshot = savedCurrentFrameSnapshot;
            savedCurrentFrameSnapshot = null;
            if (snapshot == null)
            {
                Log.Message("[AtmosphereOverhaul] This save was last played with vanilla weather derivation and holds no simulator atmosphere; starting the weather like a new world.");
                return true;
            }
            if (snapshot.TryCreateFrame(out GlobalAtmosphereFrame frame) && frame != null && frame.EngineCheckpoint != null && FrameFitsThisWorld(frame))
            {
                GpuAutodriveGlobalClimateEngine.SetAdaptationSource(frame.EngineCheckpoint);
                Log.Message("[AtmosphereOverhaul] This save was last played with vanilla weather derivation; adapting its stored simulator atmosphere (from tick "
                    + frame.FrameTick + ") to the present day.");
            }
            else Log.Message("[AtmosphereOverhaul] The simulator atmosphere stored in this save cannot be used; starting the weather like a new world.");
            return true;
        }
    }
}
