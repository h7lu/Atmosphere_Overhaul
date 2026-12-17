using System;
using System.Globalization;
using System.Text;

namespace AtmosphereOverhaul.Simulation
{
    // A fresh GeneralDuct activation from Legacy may
    // inherit a duct flow above the solver's working-flow seed limit (for example
    // 64.7 Q at a 40 Q limit after a re-entry). Like the
    // pressure warm-up, the cuts whose seed flow is above that limit run with
    // the seed and Record flow limits at GuardedPortBlock.MaxQ (finite checks
    // stay) until the seed flow is within the working limit; that cut hands
    // over to the flow warm-up. A first cut already within the limit
    // ends it without relaxing anything. Bounded: at most MaxCuts cuts, and a
    // new minimum at least every StallCuts cuts; otherwise the cut fails
    // before any write. Session-local: never saved, never armed by a restore.
    internal sealed class RecoveryFlowWarmup
    {
        internal const int MaxCuts = 600, StallCuts = 100;

        private readonly object gate = new object();
        private int used = -1; // -1 unarmed, otherwise completed relaxed cuts
        private double best;
        private int sinceBest;
        private bool settled;
        private readonly StringBuilder log = new StringBuilder();

        internal void Reset()
        {
            lock (gate) { used = -1; settled = false; best = 0; sinceBest = 0; log.Clear(); }
        }

        internal void Arm()
        {
            lock (gate) { used = 0; best = double.PositiveInfinity; sinceBest = 0; settled = false; log.Clear(); }
        }

        internal bool Active { get { lock (gate) return used >= 0; } }

        internal string State()
        {
            lock (gate)
                return used < 0 ? (settled ? "settled" : "none")
                    : string.Format(CultureInfo.InvariantCulture, "active {0}/{1} best {2:0.###} Q", used, MaxCuts, best);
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

        // Worker, at cut entry, before anything is written. True relaxes the
        // flow limits to MaxQ for this cut. handoff is true on the cut that
        // settles after at least one relaxed cut (arm the flow warm-up from it).
        internal bool Relax(double seedQ, double workingQ, out bool handoff)
        {
            handoff = false;
            lock (gate)
            {
                if (used < 0) return false;
                var culture = CultureInfo.InvariantCulture;
                int cut = used + 1;
                if (double.IsNaN(seedQ) || double.IsInfinity(seedQ) || !(workingQ > 0))
                {
                    used = -1;
                    log.AppendFormat(culture, "entry flow warm-up cut {0}: FAILED: non-finite seed flow.\n", cut);
                    throw new InvalidOperationException("AffineDynamicSolve: recovery entry flow warm-up saw non-finite flow (cut " + cut + ")");
                }
                if (seedQ <= workingQ)
                {
                    if (used > 0)
                        log.AppendFormat(culture, "entry flow warm-up cut {0}: seed max|Q| {1:0.###} <= {2:R} Q, settled; working limit restored, flow warm-up from this cut.\n",
                            cut, seedQ, workingQ);
                    handoff = used > 0;
                    used = -1;
                    settled = true;
                    return false;
                }
                if (used == 0)
                    log.AppendFormat(culture, "entry flow warm-up armed: seed max|Q| {0:0.###} is above the {1:R} Q working limit; flow limits at {2:0} Q (finite checks stay) for at most {3} cuts, new minimum required every {4}.\n",
                        seedQ, workingQ, GuardedPortBlock.MaxQ, MaxCuts, StallCuts);
                if (seedQ < best) { best = seedQ; sinceBest = 0; } else sinceBest++;
                string failure = cut > MaxCuts ? "did not fall to the working limit within " + MaxCuts + " cuts"
                    : sinceBest >= StallCuts ? "no new minimum in " + StallCuts + " cuts" : null;
                if (failure != null)
                {
                    log.AppendFormat(culture, "entry flow warm-up cut {0}: seed max|Q| {1:0.###}, best {2:0.###} Q; FAILED: {3}\n",
                        cut, seedQ, best, failure);
                    used = -1;
                    throw new InvalidOperationException(string.Format(culture,
                        "AffineDynamicSolve: recovery entry flow warm-up {0} (cut {1}, seed max|Q| {2:0.###}, best {3:0.###} Q)",
                        failure, cut, seedQ, best));
                }
                used = cut;
                return true;
            }
        }
    }
}
