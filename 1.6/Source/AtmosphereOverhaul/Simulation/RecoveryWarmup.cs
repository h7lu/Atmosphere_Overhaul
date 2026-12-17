using System;
using System.Globalization;
using System.Text;

namespace AtmosphereOverhaul.Simulation
{
    // A fresh GeneralDuct activation inherits the
    // Legacy duct flow. For at most Cuts cuts the Record screen may use the
    // working-set limit while the largest terminal flow strictly falls; it
    // ends for the session once a cut is within the normal screen.
    // Session-local: never saved, never armed by a cold load.
    internal sealed class RecoveryWarmup
    {
        internal const int Cuts = 10;

        // Fan-rated Record screen for GeneralDuct. A duct fan's free
        // delivery is DuctNetwork.FanMaxFlow per fan at full speed; a grille
        // may carry at most what all fans drive plus pressure relaxation, so
        // allow FanRatedFactor x the summed rating. Never below the default
        // screen, never above the working-set limit or GuardedPortBlock.MaxQ.
        internal const double FanRatedFactor = 1.5;
        internal static double FanRatedLimit(double defaultQ, double workingQ, int fans)
        {
            if (fans <= 0 || !(defaultQ > 0) || !(workingQ >= defaultQ)) return defaultQ;
            double rated = FanRatedFactor * DuctNetwork.FanMaxFlow * fans;
            return Math.Max(defaultQ, Math.Min(Math.Min(workingQ, GuardedPortBlock.MaxQ), rated));
        }

        private string basis = "default";
        internal void NoteBasis(double limitQ, double defaultQ)
        {
            lock (gate) basis = limitQ > defaultQ ? "fan-rated " + limitQ.ToString("R", CultureInfo.InvariantCulture) + " Q"
                : "default " + defaultQ.ToString("R", CultureInfo.InvariantCulture) + " Q";
        }
        internal string Basis() { lock (gate) return basis; }
        private readonly object gate = new object();
        private int used = -1; // -1 unarmed, otherwise completed warm-up cuts
        private bool settled;
        private readonly StringBuilder log = new StringBuilder();

        internal void Arm()
        {
            lock (gate) { used = 0; settled = false; log.Clear(); }
        }

        // Main thread: the settle or failure line since the last call.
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

        internal string State()
        {
            lock (gate)
                return used < 0 ? (settled ? "settled" : "none") : "active " + used + "/" + Cuts;
        }

        // Worker, before Record. Returns the screen for this cut, or throws
        // (and so quarantines) when the rule fails. Nothing is written yet.
        internal double Limit(double[] exact, double[] prior, double fPerQ, double normalQ, double workingQ)
        {
            lock (gate)
            {
                if (used < 0) return normalQ;
                var culture = CultureInfo.InvariantCulture;
                double now = MaxAbs(exact, fPerQ), before = MaxAbs(prior, 1d);
                int cut = used + 1;
                if (now <= normalQ)
                {
                    log.AppendFormat(culture, "warm-up cut {0}: max|Q| {1:0.###} <= {2:R} Q, settled; normal screen from now on.\n",
                        cut, now, normalQ);
                    used = -1;
                    settled = true;
                    return normalQ;
                }
                string failure = cut > Cuts ? "did not settle within " + Cuts + " cuts"
                    : !(now < before) ? "max|Q| did not decrease"
                    : !(now <= workingQ) ? "max|Q| above the working limit " + workingQ.ToString("R", culture) + " Q" : null;
                if (failure != null)
                {
                    log.AppendFormat(culture, "warm-up cut {0}: max|Q| {1:0.###} (prior {2:0.###}), normal screen {3:R} Q; FAILED: {4}\n",
                        cut, now, before, normalQ, failure);
                    used = -1;
                    throw new InvalidOperationException(string.Format(culture,
                        "AffineDynamicSolve: recovery warm-up {0} (cut {1}, max|Q| {2:0.###}, prior {3:0.###}, screen {4:R} Q)",
                        failure, cut, now, before, normalQ));
                }
                used = cut;
                return workingQ;
            }
        }

        private static double MaxAbs(double[] values, double scale)
        {
            double max = 0;
            if (values != null) foreach (double v in values) max = Math.Max(max, Math.Abs(v / scale));
            return max;
        }
    }
}
