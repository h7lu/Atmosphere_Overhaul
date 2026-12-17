using System;
using System.Globalization;
using System.Text;

namespace AtmosphereOverhaul.Simulation
{
    // When the duct-coupled domain is above
    // the pressure envelope at activation or at a checkpoint restore, Recovery
    // runs with the envelope suspended on that domain until its stored peak
    // falls below GuardedPortBlock.MaxPa. Finite checks stay on. During those cuts the working-flow and Record limits
    // are GuardedPortBlock.MaxQ, because the flow the high pressure drives is
    // above the working limit; at settlement the flow warm-up takes
    // over (TakeHandoff). Bounded: at most MaxCuts cuts, and a new minimum at
    // least every StallCuts cuts; otherwise the cut fails before any write and
    // the ordinary quarantine follows. Session-local: never saved.
    internal sealed class RecoveryPressureWarmup
    {
        internal const int MaxCuts = 600, StallCuts = 100;

        private readonly object gate = new object();
        private int used = -1; // -1 unarmed, otherwise completed warm-up cuts
        private double best;
        private int sinceBest;
        private bool settled, handoff;
        private readonly StringBuilder log = new StringBuilder();

        internal void Reset()
        {
            lock (gate) { used = -1; settled = false; handoff = false; best = 0; sinceBest = 0; }
        }

        internal void Arm(double peakPa, string where)
        {
            lock (gate)
            {
                used = 0; best = peakPa; sinceBest = 0; settled = false; handoff = false;
                log.AppendFormat(CultureInfo.InvariantCulture,
                    "pressure warm-up armed: duct-coupled max|p| {0:0} Pa at {1} is above {2:0} Pa; envelope suspended on that domain and flow limits at {5:0} Q (finite checks stay) for at most {3} cuts, new minimum required every {4}.\n",
                    peakPa, where, GuardedPortBlock.MaxPa, MaxCuts, StallCuts, GuardedPortBlock.MaxQ);
            }
        }

        internal bool Active { get { lock (gate) return used >= 0; } }

        // Worker, at cut entry: true once, on the cut where the warm-up settled.
        internal bool TakeHandoff()
        {
            lock (gate) { bool h = handoff; handoff = false; return h; }
        }

        internal string State()
        {
            lock (gate)
                return used < 0 ? (settled ? "settled" : "none")
                    : string.Format(CultureInfo.InvariantCulture, "active {0}/{1} best {2:0} Pa", used, MaxCuts, best);
        }

        // Main thread: the start, settle or failure lines since the last call.
        internal string TakeLog()
        {
            lock (gate)
            {
                if (log.Length == 0) return null;
                string text = log.ToString();
                log.Clear();
                return text;
            }
        }

        // Worker, at cut entry, before anything is written. True keeps the
        // envelope suspended for this cut; throws when the bound fails.
        internal bool Suspend(double peakPa)
        {
            lock (gate)
            {
                if (used < 0) return false;
                var culture = CultureInfo.InvariantCulture;
                int cut = used + 1;
                if (double.IsNaN(peakPa) || double.IsInfinity(peakPa))
                {
                    used = -1;
                    log.AppendFormat(culture, "pressure warm-up cut {0}: FAILED: non-finite pressure.\n", cut);
                    throw new InvalidOperationException("AffineDynamicSolve: recovery pressure warm-up saw non-finite pressure (cut " + cut + ")");
                }
                if (peakPa < GuardedPortBlock.MaxPa)
                {
                    log.AppendFormat(culture, "pressure warm-up cut {0}: duct-coupled max|p| {1:0} Pa < {2:0} Pa, settled; envelope restored, flow warm-up from this cut.\n",
                        cut, peakPa, GuardedPortBlock.MaxPa);
                    used = -1;
                    settled = true;
                    handoff = true;
                    return false;
                }
                if (peakPa < best) { best = peakPa; sinceBest = 0; } else sinceBest++;
                string failure = cut > MaxCuts ? "did not fall below " + GuardedPortBlock.MaxPa.ToString("0", culture) + " Pa within " + MaxCuts + " cuts"
                    : sinceBest >= StallCuts ? "no new minimum in " + StallCuts + " cuts" : null;
                if (failure != null)
                {
                    log.AppendFormat(culture, "pressure warm-up cut {0}: duct-coupled max|p| {1:0} Pa, best {2:0} Pa; FAILED: {3}\n",
                        cut, peakPa, best, failure);
                    used = -1;
                    throw new InvalidOperationException(string.Format(culture,
                        "AffineDynamicSolve: recovery pressure warm-up {0} (cut {1}, max|p| {2:0} Pa, best {3:0} Pa)",
                        failure, cut, peakPa, best));
                }
                used = cut;
                return true;
            }
        }
    }
}
