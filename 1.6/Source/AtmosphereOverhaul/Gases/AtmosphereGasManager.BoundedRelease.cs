#if RW17
namespace AtmosphereOverhaul.Gases
{
    public sealed partial class AtmosphereGasManager
    {
        internal bool PauseHasMoverTransfers => pendingAirMoverGas.Count != 0;
    }
}
#endif
