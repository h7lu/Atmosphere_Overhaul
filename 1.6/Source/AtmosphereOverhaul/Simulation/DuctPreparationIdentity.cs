using System;

namespace AtmosphereOverhaul.Simulation
{
    // Identity of one duct preparation, so a result applies only to the
    // inputs it was computed for. One owner, serialized by the caller. It
    // identifies inputs; it does not certify a numerical result.
    internal sealed class DuctPreparationIdentity
    {
        internal enum Stage { Empty, Preparing, Prepared, Solving, Recorded }
        internal sealed class Attempt { }
        internal sealed class Lease
        {
            internal readonly long Generation;
            internal Lease(long generation) { Generation = generation; }
        }
        internal sealed class Receipt { }

        // Exact ordered, represented response. Component arrays and raw Y use
        // the Native layout. Geometry/eligibility and SPD are separate checks.
        internal sealed class Response
        {
            internal long AirStamp;
            internal int[] PortIds, PortCells, Components, Order, Counts, Starts, Offsets;
            internal bool[] Open;
            internal bool AllowEmpty;
            internal double[] Y, F0;
            internal double PaPerUnit, FPerQ;

            internal Response Capture()
            {
                int n = PortCells == null ? 0 : PortCells.Length;
                Need(PortCells != null && (n > 0 || AllowEmpty) && Length(PortIds,n) && Length(Components,n) && Length(Open,n)
                    && Length(F0,n), "response port shape");
                Need(Counts != null && Length(Starts,Counts.Length) && Length(Offsets,Counts.Length)
                    && Order != null && Y != null, "response component shape");
                Need(AirStamp >= 0 && Finite(PaPerUnit) && PaPerUnit > 0
                    && Finite(FPerQ) && FPerQ > 0, "response stamp/scales");
                foreach (double v in Y) Need(Finite(v), "nonfinite Y");
                foreach (double v in F0) Need(Finite(v), "nonfinite F0");
                var copy = (Response)MemberwiseClone();
                copy.PortIds = Clone(PortIds); copy.PortCells = Clone(PortCells);
                copy.Components = Clone(Components); copy.Open = Clone(Open);
                copy.Order = Clone(Order); copy.Counts = Clone(Counts);
                copy.Starts = Clone(Starts); copy.Offsets = Clone(Offsets);
                copy.Y = Clone(Y); copy.F0 = Clone(F0);
                return copy;
            }

            internal bool Matches(Response other)
            {
                return other != null && AirStamp == other.AirStamp && AllowEmpty == other.AllowEmpty
                    && PaPerUnit == other.PaPerUnit && FPerQ == other.FPerQ
                    && Same(PortIds,other.PortIds) && Same(PortCells,other.PortCells)
                    && Same(Components,other.Components) && Same(Open,other.Open)
                    && Same(Order,other.Order) && Same(Counts,other.Counts)
                    && Same(Starts,other.Starts) && Same(Offsets,other.Offsets)
                    && Same(Y,other.Y) && Same(F0,other.F0);
            }
        }

        private object graph;
        private Attempt attempt;
        private Lease lease;
        private Receipt receipt;
        private Response snapshot;
        private long generation;
        internal Stage CurrentStage { get; private set; }

        // Nonzero seed is solely a detached overflow-test seam. Runtime owner
        // starts at zero; no save field or process-global counter is needed.
        internal DuctPreparationIdentity(long initialGeneration = 0)
        {
            Need(initialGeneration >= 0, "negative generation");
            generation = initialGeneration;
        }
        private static void Need(bool ok, string reason)
        { if (!ok) throw new InvalidOperationException("DuctPreparationIdentity: " + reason); }
        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Length(Array a, int n) => a != null && a.Length == n;
        private static T[] Clone<T>(T[] a) => (T[])a.Clone();
        private static bool Same<T>(T[] a, T[] b) where T : IEquatable<T>
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i=0; i<a.Length; i++) if (!a[i].Equals(b[i])) return false;
            return true;
        }
        private void Clear()
        {
            graph = null; attempt = null; lease = null; receipt = null; snapshot = null;
            CurrentStage = Stage.Empty;
        }

        // Enter before PrepareStep writes. An unsuccessful or absent graph
        // cannot leave the previous preparation usable. Never replace an
        // in-flight solve or unconsumed Record receipt.
        internal Attempt Begin(object network)
        {
            Need(CurrentStage != Stage.Solving && CurrentStage != Stage.Recorded,
                "active transaction");
            Clear();
            if (network == null) return null;
            graph = network; attempt = new Attempt(); CurrentStage = Stage.Preparing;
            return attempt;
        }
        private void RequireAttempt(Attempt token)
        {
            Need(CurrentStage == Stage.Preparing && token != null
                && ReferenceEquals(token,attempt), "stale attempt");
        }
        internal void Cancel(Attempt token)
        {
            RequireAttempt(token); Clear();
        }
        internal Lease Publish(Attempt token, object network, Response represented)
        {
            RequireAttempt(token);
            try
            {
                Need(ReferenceEquals(network,graph), "graph mismatch");
                Need(represented != null, "missing response");
                Response captured = represented.Capture();
                long next = checked(generation + 1);
                var published = new Lease(next);
                snapshot = captured; generation = next; lease = published; attempt = null;
                CurrentStage = Stage.Prepared;
                return published;
            }
            catch { Clear(); throw; }
        }
        private void RequireLease(Lease token, Stage expected)
        {
            Need(token != null && ReferenceEquals(token,lease), "stale lease");
            Need(CurrentStage == expected, "wrong stage");
        }
        private void RequireResponse(object network, Response represented)
        {
            Need(ReferenceEquals(network,graph), "graph mismatch");
            Need(snapshot.Matches(represented), "response changed");
        }
        internal void AcquireSolve(Lease token, object network, Response represented)
        {
            RequireLease(token,Stage.Prepared); RequireResponse(network,represented);
            CurrentStage = Stage.Solving;
        }
        internal void RequireSolve(Lease token, object network, Response represented)
        {
            RequireLease(token,Stage.Solving); RequireResponse(network,represented);
        }

        // Caller checks RequireSolve before actual Native Record; this marks
        // its successful completion, not the write itself. A distinct receipt
        // allows Finish handoff without keeping the solve lease usable.
        internal Receipt MarkRecorded(Lease token, object network, Response represented)
        {
            RequireSolve(token,network,represented);
            receipt = new Receipt(); CurrentStage = Stage.Recorded;
            return receipt;
        }
        internal void RequireFinish(Receipt token, object network, Response represented)
        {
            Need(CurrentStage == Stage.Recorded && token != null
                && ReferenceEquals(token,receipt), "stale receipt");
            RequireResponse(network,represented);
        }
        // Consume at the Finish boundary BEFORE the physical state mutates.
        // The caller must retain the same graph under its existing ownership
        // until transport/gas consumption completes; this helper owns no gas.
        internal void ConsumeFinish(Receipt token, object network, Response represented)
        {
            RequireFinish(token,network,represented); Clear();
        }
        // Caller restores owned pressure/Record state separately on rejection.
        // A stale token cannot abort another owner's current transaction.
        internal void Reject(Lease token)
        {
            Need(token != null && ReferenceEquals(token,lease), "stale lease");
            Clear();
        }
    }
}
