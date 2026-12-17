#if RW17
namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        internal float PausedOxygenResidual(int cell, bool scratch=false) =>
            (scratch ? oxygenResidualWrite : oxygenResidual)?[cell] ?? 0f;

        internal bool PausedOxygenShape() => Oxygen?.Read?.Length==Size &&
            ((oxygenResidual==null && oxygenResidualWrite==null) ||
             (oxygenResidual?.Length==Size && oxygenResidualWrite?.Length==Size && oxygenResidual!=oxygenResidualWrite));

        internal void InstallPausedOxygen(float[] live,float[] scratch)
        {
            oxygenResidual=live;
            oxygenResidualWrite=scratch;
        }
    }
}
#endif
