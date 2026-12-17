using System;
using System.Threading.Tasks;

namespace AtmosphereOverhaul.Simulation
{
    // Main-thread worker-handle and input-refresh checks shared by the map
    // owner. The exact solver lease and Record/Finish receipt remain separate owners.
    internal static class AffineCycleFence
    {
        // The owner may carry raw offers across a refresh only after
        // checking their generation, order and each affected receiver.
        internal static bool CanRefreshInputs(int committed, int observed, int count,
            bool active, bool claimed, int headEnd, int notification, int now, int verifiedInterval = 0)
        {
            if (committed < 0 || observed < committed || observed > now || notification > now)
                return false;
            if (verifiedInterval > 0 && count > 0)
                return notification >= committed && claimed == active &&
                    headEnd - (long)committed == verifiedInterval &&
                    observed - (long)committed == (long)count * verifiedInterval;
            if (notification < observed) return false;
            return active
                ? claimed && count == 1 && headEnd == observed && observed > committed
                : !claimed && count == 0 && observed == committed;
        }

        // Call only on a settled handle. Shared with the ordinary scheduler;
        // this checks status, not whether any physical mutation was restored.
        internal static void RequireSettledSuccess(Task task, Exception error)
        {
            if (task == null) return;
            if (task.Status == TaskStatus.RanToCompletion && error == null) return;
            throw error ?? (task.IsFaulted ? task.Exception.GetBaseException()
                : (Exception)new InvalidOperationException("Cycle fence: worker canceled or incomplete"));
        }

        // Completion is not consumption. A completed handle still belongs to
        // its collector until the owner explicitly clears it.
        internal static bool LocalHandlesConsumed(Task local, Task patch)
            => local == null && patch == null;
    }
}
