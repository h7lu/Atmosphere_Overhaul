#if RW17
using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        // Under incomingDeltasLock until ownership passes to one sealed cut.
        // Old saves can have an aggregate additive prefix before this sequence.
        private List<OxygenOperation> incomingOxygenOperations;

#if RW17
        // The request can arrive after the producers for the first cut.
        // Keep the ordinary delta intact until admission succeeds. Even two
        // additions before the first release can clip in different directions.
        private List<OxygenOperation> firstCutOxygen;

        private void ActivateRecoveryOxygen()
        {
            if (!(firstCutOxygen?.Count > 0)) return;
            incomingOxygenDeltas = null;
            incomingOxygenOperations = firstCutOxygen;
            firstCutOxygen = null;
        }

        private void QueueOxygenOperationLocked(int cell, float value, float fraction)
        {
            ref var operations = ref (recovery == null ? ref firstCutOxygen : ref incomingOxygenOperations);
            if (operations == null) operations = new List<OxygenOperation>();
            operations.Add(new OxygenOperation(cell, value, fraction));
        }

        private void QueueOxygenDeltaLocked(int cell, float delta, int size)
        {
            if (delta != 0f) QueueOxygenOperationLocked(cell, delta, 0f);
            if (recovery != null) return;
            EnsureBufferLocked(ref incomingOxygenDeltas, size);
            incomingOxygenDeltas[cell] += delta;
        }
#endif

        // Diagnostics for the refusal message only: the first invalid operation.
        private string OxygenOperationRefusal(bool allowAmbient)
        {
            if (!allowAmbient) return " (ambient channel not allowed, " + incomingOxygenOperations.Count + " ops)";
            foreach (var op in incomingOxygenOperations)
                if (!ValidOxygenOperation(op))
                    return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        " (first invalid of {0}: cell {1} ({2},{3}) value {4:R} fraction {5:R} obstacle {6:R})",
                        incomingOxygenOperations.Count, op.Cell, op.Cell % engine.Width, op.Cell / engine.Width, op.Value, op.Fraction,
                        (uint)op.Cell < engine.Size ? engine.ObstacleMask[op.Cell] : float.NaN);
            return "";
        }

        // An additive operation (fraction 0, e.g.
        // breathing or plants) is valid on any map cell when finite and is
        // added to that cell as Legacy does, also when a door closed on it
        // after it was queued. A mixing operation still needs an open cell.
        private bool ValidOxygenOperation(OxygenOperation op) =>
            op.Fraction == 0f
                ? (uint)op.Cell < (uint)engine.Size && IsFinite(op.Value) && op.Value != 0f
                : ValidPoint(op.Cell, op.Value) && op.Fraction > 0f && op.Fraction <= 1f && op.Value >= 0f && op.Value <= 100f;

        private void RequireOxygenReceivers(List<OxygenOperation> operations)
        {
            if (operations == null) return;
            if (engine.ObstacleMask?.Length != engine.Size || !engine.PausedOxygenShape())
                throw new InvalidOperationException("Missing oxygen receiver.");
            foreach (var op in operations)
            {
                if (!ValidOxygenOperation(op) || engine.Oxygen.Read[op.Cell] > 100 ||
                    !(Math.Abs(engine.PausedOxygenResidual(op.Cell)) <= .5f))
                    throw new InvalidOperationException("Invalid ordered oxygen input or receiver.");
            }
        }

        private void ApplyOxygenOperations(List<OxygenOperation> operations)
        {
            if (operations == null) return;
            foreach (var op in operations)
                if (op.Fraction == 0f) engine.AddOxygenPercent(op.Cell, op.Value);
                else engine.MixOxygenPercent(op.Cell, op.Value, op.Fraction);
        }
    }
}
#endif
