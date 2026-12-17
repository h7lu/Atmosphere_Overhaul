#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        // Per-cut producer offers for Recovery. Capture only producer-owned data.
        // Field-dependent operations wait for the preceding gas and local result.
        private sealed class IntervalOffers
        {
            internal int End, Generation;
            internal bool Claimed;
            internal readonly List<(int cell, float heat, float water, float oxygen,
                float mist, float weight, float mix)> Cells =
                new List<(int, float, float, float, float, float, float)>();
            internal readonly List<(int cell, float heat, float water)> Rates =
                new List<(int, float, float)>();
            internal int[] PointCells;
            internal float[] PointVolumes;
            internal List<OxygenOperation> OxygenOperations;
            // Each list keeps the Legacy producer
            // order: queued velocity impulses in cell order (drain), source
            // oxygen in registry order (after queued oxygen), and source
            // target wind as the bounded post-solver command list.
            internal List<(int cell, float oxygen)> RateOxygen;
            internal List<(int cell, float vx, float vz)> Velocity;
            internal List<(int cell, Vector2 target, float blend)> Wind;
            internal bool HasSourceChannels => RateOxygen?.Count > 0 || Velocity?.Count > 0 || Wind?.Count > 0;

            internal void AddWind(int cell, float x, float y, float blend) =>
                (Wind ?? (Wind = new List<(int, Vector2, float)>())).Add((cell, new Vector2(x, y), blend));
        }

        // Fraction zero denotes a genuine signed addition. A replacement
        // always has a positive fraction, even for oxygen-free gas.
        private readonly struct OxygenOperation
        {
            internal readonly int Cell;
            internal readonly float Value, Fraction;

            internal OxygenOperation(int cell, float value, float fraction)
            {
                Cell = cell;
                Value = value;
                Fraction = fraction;
            }
        }

        // The ambient base is still worker-owned. Exclude terms that could
        // overflow even a finite base before transferring ownership.
        private static bool CanReserveTerm(float value) => IsFinite(float.MaxValue + Math.Abs(value));

        // Diagnostic only: why the last ReserveOffers call returned false.
        private string offerRefusal;

#if RW17
        internal bool CanAcceptRecoveryOffer(int cell)
        {
            if (recovery == null) return true;
            if (recovery.MainThread != Environment.CurrentManagedThreadId || ordinaryCycleFailure != null ||
                !IntervalCellOpen(cell)) return false;
            // A cut cannot carry a source on a cell awaiting a mask reset.
            return ventHistory == null || !ventHistory.Changes.Any(e => e.Cell == cell && e.DoorBefore.HasValue);
        }

        private void RequireFirstRecoveryInputs(int origin, int tick)
        {
            RequireOxygenReceivers(firstCutOxygen);
            if (tick != CurrentGameTick)
                throw new InvalidOperationException($"Unsupported first recovery inputs: tick {tick} != current {CurrentGameTick}.");
            if (!ReserveOffers(new Queue<IntervalOffers>(), 1, origin, 0, previewOnly: true))
                throw new InvalidOperationException("Unsupported first recovery inputs: " + (offerRefusal ?? "unknown") + ".");
        }
#endif

        private bool ReserveOffers(Queue<IntervalOffers> queue, int limit, int anchor, int generation,
            bool previewOnly = false)
        {
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                int end = CurrentGameTick;
                offerRefusal = null;
                if (queue.Count >= limit || anchor < 0 || end - anchor != PartialInterval ||
                    (queue.Count > 0 && (queue.Last().End != anchor || queue.Last().Generation != generation)))
                {
                    offerRefusal = $"queue {queue.Count}/{limit}, anchor {anchor}, end {end}";
                    return false;
                }
                // A stock channel can be absent until the first producer uses it.
                // Never resize or discard an existing buffer on refusal.
                var operations = incomingOxygenOperations;
                bool replaceLegacy = false;
#if RW17
                replaceLegacy = previewOnly && firstCutOxygen?.Count > 0;
                if (replaceLegacy) operations = firstCutOxygen;
#endif
                offerRefusal = AdditiveRefusal(anchor, end, true, allowMissingBuffers: true,
                    replacingLegacyOxygen: replaceLegacy);
                if (offerRefusal != null) return false;
                var heat = incomingTemperatureDeltas ?? new float[engine.Size];
                var moisture = incomingMoistureDeltas ?? new float[engine.Size];
                var cut = new IntervalOffers { End = end, Generation = generation, OxygenOperations = operations };
                var velocityX = incomingVelocityXDeltas;
                var velocityZ = incomingVelocityZDeltas;
                var additive = replaceLegacy ? null : incomingOxygenDeltas;
                for (int i = 0; i < engine.Size; ++i)
                {
                    float h = heat[i], w = moisture[i];
                    float o = additive?[i] ?? 0f, m = incomingMistDeltas?[i] ?? 0f;
                    float weight = incomingMixWeight?[i] ?? 0f, mix = incomingMixHeat?[i] ?? 0f;
                    if ((Bits(h) | Bits(w) | Bits(o) | Bits(m) | Bits(weight) | Bits(mix)) == 0) continue;
                    if (!CanReserveTerm(h) || !CanReserveTerm(w) || !CanReserveTerm(m))
                    {
                        offerRefusal = $"unbounded cell term {i}: heat={h:R} water={w:R} mist={m:R}";
                        return false;
                    }
                    cut.Cells.Add((i, h, w, o, m, weight, mix));
                }
                for (int i = 0; i < engine.Size; ++i)
                {
                    float vx = velocityX?[i] ?? 0f, vz = velocityZ?[i] ?? 0f;
                    if ((Bits(vx) | Bits(vz)) == 0) continue;
                    if (!CanReserveTerm(vx) || !CanReserveTerm(vz))
                    {
                        offerRefusal = $"unbounded velocity term {i}: vx={vx:R} vz={vz:R}";
                        return false;
                    }
                    (cut.Velocity ?? (cut.Velocity = new List<(int, float, float)>())).Add((i, vx, vz));
                }
                foreach (var src in continuousSources.Values)
                {
                    int dt = end - src.LastAppliedTick;
                    if (dt == 0) continue;
                    float h = src.RatesPerTick.TemperaturePerTick * dt;
                    float w = src.RatesPerTick.MoisturePerTick * dt;
                    if (!CanReserveTerm(h) || !CanReserveTerm(w))
                    {
                        offerRefusal = $"unbounded source term {src.Id} at {src.CellIndex}: heat={h:R} water={w:R}";
                        return false;
                    }
                    cut.Rates.Add((src.CellIndex, h, w));
                    float o = src.RatesPerTick.OxygenPercentPerTick * dt;
                    if (o == 0f) continue;
                    if (!CanReserveTerm(o))
                    {
                        offerRefusal = $"unbounded source oxygen {src.Id} at {src.CellIndex}: oxygen={o:R}";
                        return false;
                    }
                    (cut.RateOxygen ?? (cut.RateOxygen = new List<(int, float)>())).Add((src.CellIndex, o));
                }
                // The same capture the bounded launch hands to the solver worker.
                cut.Wind = SourceWindCommands(end);
                cut.PointCells = new int[pendingPointVolumes.Count];
                cut.PointVolumes = new float[cut.PointCells.Length];
                int n = 0;
                foreach (var pair in pendingPointVolumes)
                {
                    cut.PointCells[n] = pair.Key;
                    cut.PointVolumes[n++] = pair.Value;
                }

                // Fresh opt-in verifies the same complete cut without consuming
                // it. The normal launch still owns the only producer transfer.
                if (previewOnly) return true;
                // Allocate everything before advancing cursors or clearing any channel.
                queue.Enqueue(cut);
                incomingOxygenOperations = null;
                incomingTemperatureDeltas = heat;
                incomingMoistureDeltas = moisture;
                foreach (var item in cut.Cells)
                {
                    int i = item.cell;
                    incomingTemperatureDeltas[i] = incomingMoistureDeltas[i] = 0;
                    if (incomingOxygenDeltas != null) incomingOxygenDeltas[i] = 0;
                    if (incomingMistDeltas != null) incomingMistDeltas[i] = 0;
                    if (incomingMixWeight != null) incomingMixWeight[i] = incomingMixHeat[i] = 0;
                }
                if (cut.Velocity != null)
                    foreach (var item in cut.Velocity)
                    {
                        if (velocityX != null) velocityX[item.cell] = 0;
                        if (velocityZ != null) velocityZ[item.cell] = 0;
                    }
                pendingPointVolumes.Clear();
                foreach (var src in continuousSources.Values)
                {
                    if (src.LastAppliedTick == end) continue;
                    src.LastApplicationDeltaTicks = end - src.LastAppliedTick;
                    src.LastAppliedTick = src.PatchLastAppliedTick = end;
                }
                // As in DrainBoundedIncoming: the captured command owns this span.
                foreach (var src in continuousSources.Values)
                    if (src.RatesPerTick.MaintainTargetWind && src.RatesPerTick.TargetWindBlendPerTick > 0f)
                        src.LastApplicationDeltaTicks = 0;
                return true;
            }
        }

        // Caller owns the engine and has prepared outdoor deltas. Never touch
        // the next producer batch here. A claimed cut cannot be replayed.
        private void ApplyOffers(IntervalOffers cut, int committed, int generation)
        {
            if (cut.Claimed || cut.End - committed != PartialInterval || cut.Generation != generation ||
                pendingTemperatureDeltas?.Length != engine.Size || pendingMoistureDeltas?.Length != engine.Size)
                throw new InvalidOperationException("Wrong interval owner or receiver.");
            var mist = engine.Mist?.Read;
            RequireOxygenReceivers(cut.OxygenOperations);
            foreach (var item in cut.Cells)
                if (!((Bits(item.mist) | Bits(item.weight) | Bits(item.mix)) != 0
                        ? ValidPoint(item.cell, item.heat) : ValidAdditiveCell(item.cell, item.heat)) ||
                    (item.mist != 0 && mist?.Length != engine.Size) ||
                    (item.oxygen != 0 && engine.Oxygen?.Read?.Length != engine.Size))
                    throw new InvalidOperationException("Missing interval field.");
            foreach (var rate in cut.Rates)
                if (!ValidPoint(rate.cell, rate.heat)) throw new InvalidOperationException("Missing rate target.");
            if (cut.RateOxygen != null)
                foreach (var rate in cut.RateOxygen)
                    if (!ValidPoint(rate.cell, rate.oxygen) || engine.Oxygen?.Read?.Length != engine.Size)
                        throw new InvalidOperationException("Missing source oxygen target.");
            float[] vxField = engine.VelocityX?.Read, vzField = engine.VelocityZ?.Read;
            if (cut.Velocity != null)
                foreach (var item in cut.Velocity)
                    if (!ValidAdditiveCell(item.cell, item.vx) || !IsFinite(item.vz) ||
                        vxField?.Length != engine.Size || vzField?.Length != engine.Size)
                        throw new InvalidOperationException("Missing velocity target.");
            if (cut.Wind != null)
                foreach (var item in cut.Wind)
                    if (!ValidPoint(item.cell, item.blend)) throw new InvalidOperationException("Missing wind target.");
            for (int n = 0; n < cut.PointCells.Length; ++n)
                if (!ValidPoint(cut.PointCells[n], cut.PointVolumes[n]))
                    throw new InvalidOperationException("Missing point target.");

            if (cut.OxygenOperations != null) engine.EnsureOxygenResiduals();
            cut.Claimed = true;
            foreach (var item in cut.Cells)
            {
                int i = item.cell;
                if (item.heat != 0) pendingTemperatureDeltas[i] += item.heat;
                if (item.weight > 0)
                    engine.AddTemperatureDelta(i,
                        (item.mix / item.weight - engine.GetTemperature(i)) * Math.Min(1f, item.weight));
                if (item.water != 0) pendingMoistureDeltas[i] += item.water;
                if (item.mist != 0)
                {
                    float next = mist[i] + item.mist;
                    mist[i] = next < 0 ? 0 : next;
                }
                if (item.oxygen != 0) engine.AddOxygenPercent(i, item.oxygen);
            }
            // Legacy drain order: velocity impulses scale by the live mask.
            if (cut.Velocity != null)
                foreach (var item in cut.Velocity)
                {
                    float mask = engine.ObstacleMask[item.cell];
                    if (item.vx != 0) vxField[item.cell] += item.vx * mask;
                    if (item.vz != 0) vzField[item.cell] += item.vz * mask;
                }
            ApplyOxygenOperations(cut.OxygenOperations);
            foreach (var rate in cut.Rates)
            {
                if (rate.heat != 0) pendingTemperatureDeltas[rate.cell] += rate.heat;
                if (rate.water != 0) pendingMoistureDeltas[rate.cell] += rate.water;
            }
            // ApplyContinuousSourcesUnsafe adds source oxygen after the drain.
            if (cut.RateOxygen != null)
                foreach (var rate in cut.RateOxygen) engine.AddOxygenPercent(rate.cell, rate.oxygen);
            preparedPointCells = cut.PointCells;
            preparedPointVolumes = cut.PointVolumes;
        }
    }
}
#endif
