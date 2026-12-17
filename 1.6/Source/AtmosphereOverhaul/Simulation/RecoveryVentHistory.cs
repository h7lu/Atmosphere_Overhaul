#if RW17
using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AtmosphereOverhaul.Simulation
{
    // Closed vents have effective limit zero. Door commands share the ordered
    // edit timeline; DoorBefore records the served open state before the group.
    internal sealed class RecoveryVentHistory
    {
        internal readonly List<(int Id, int Cell, bool X, float Limit, float Left, float Right)> Open =
            new List<(int, int, bool, float, float, float)>();
        internal readonly List<(int Tick, int After, int Id, int Cell, bool X, float Limit, bool? DoorBefore)> Changes =
            new List<(int, int, int, int, bool, float, bool?)>();

        static void Need(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid recovery vent history.");
        }

        internal void Record(int tick, int after, int id, int cell, bool x, float limit, bool? doorBefore = null)
        {
            Need(tick >= after && after >= 0 && id > 0 && cell >= 0 && float.IsFinite(limit) && limit >= 0);
            if (doorBefore.HasValue) Need(!x && (limit == 0f || limit == 1f));
            foreach (var prev in Changes)
            {
                Need(prev.Tick <= tick && prev.After <= after);
                if (prev.Id == id || prev.Cell == cell)
                    Need(prev.Id == id && prev.Cell == cell && prev.X == x &&
                        prev.DoorBefore.HasValue == doorBefore.HasValue);
            }
            var sameBoundary = Changes.FindIndex(prev => prev.Id == id && prev.After == after);
            if (sameBoundary >= 0)
            {
                var previous = Changes[sameBoundary];
                if (doorBefore.HasValue)
                {
                    Need(previous.DoorBefore.HasValue && doorBefore.Value == (previous.Limit == 1f));
                    doorBefore = previous.DoorBefore;
                }
                Changes.RemoveAt(sameBoundary);
            }
            else if (doorBefore.HasValue)
            {
                for (int i = Changes.Count - 1; i >= 0; i--)
                    if (Changes[i].Id == id)
                    {
                        Need(Changes[i].DoorBefore.HasValue && doorBefore.Value == (Changes[i].Limit == 1f));
                        break;
                    }
            }
            Changes.Add((tick, after, id, cell, x, limit, doorBefore));
        }

        private int savedStart = -1, savedEnd;

        internal void CheckTimeline(int committed, int observed, IEnumerable<int> ends)
        {
            if (savedStart < 0) return;
            Need(committed == savedStart && observed == savedEnd);
            int index = 0, start = committed;
            foreach (int end in ends)
            {
                Need(end > start && end <= observed);
                while (index < Changes.Count && Changes[index].After == start)
                    Need(Changes[index++].Tick <= end);
                start = end;
            }
            Need(start == observed && (index == Changes.Count || Changes[index].After == observed));
        }

        private void Validate(int size, int tick, int committed, int observed, bool allowDoors)
        {
            Need(size > 0 && committed >= 0 && committed <= observed && observed <= tick);
            var ids = new Dictionary<int, (int cell, bool x, bool door)>();
            var cells = new HashSet<int>();
            bool hasDoor = false;
            void Owner(int id, int cell, bool x, bool door, bool baseline)
            {
                Need(id > 0 && (uint)cell < size);
                if (ids.TryGetValue(id, out var prior)) Need(!baseline && prior == (cell, x, door));
                else { Need(cells.Add(cell)); ids.Add(id, (cell, x, door)); }
            }
            foreach (var s in Open)
            {
                Owner(s.Id, s.Cell, s.X, false, true);
                Need(s.Limit > 0 && float.IsFinite(s.Limit) && s.Left >= 1e-4f && s.Left <= 1f &&
                    s.Right >= 1e-4f && s.Right <= 1f);
            }
            int last = -1, boundary = committed;
            var batch = new HashSet<int>();
            var doorValues = new Dictionary<int, bool>();
            foreach (var e in Changes)
            {
                bool door = e.DoorBefore.HasValue;
                hasDoor |= door;
                Need(allowDoors || !door);
                Owner(e.Id, e.Cell, e.X, door, false);
                if (e.After != boundary) batch.Clear();
                Need(e.Tick >= last && e.Tick <= tick && e.After <= e.Tick && e.After >= boundary &&
                    e.After <= observed && batch.Add(e.Id) && e.Limit >= 0 && float.IsFinite(e.Limit));
                if (door)
                {
                    Need(!e.X && (e.Limit == 0f || e.Limit == 1f));
                    if (doorValues.TryGetValue(e.Id, out bool previousOpen))
                        Need(previousOpen == e.DoorBefore.Value);
                    doorValues[e.Id] = e.Limit == 1f;
                }
                boundary = e.After;
                last = e.Tick;
            }
            if (allowDoors) Need(hasDoor);
        }

        private static byte[] Binding(string interval)
        {
            Need(interval != null && interval.StartsWith("R2|", StringComparison.Ordinal));
            int start = 3;
            for (int i = 0; i < 3; i++)
            {
                int end = i == 2 ? interval.Length : interval.IndexOf('|', start);
                Need(end > start && Base64.IsValid(interval.AsSpan(start, end - start)));
                start = end + 1;
            }
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var bytes = new byte[4096];
                for (int i = 0; i < interval.Length; i += bytes.Length)
                {
                    int count = Encoding.UTF8.GetBytes(interval, i, Math.Min(bytes.Length, interval.Length - i), bytes, 0);
                    sha.AppendData(bytes, 0, count);
                }
                return sha.GetHashAndReset();
            }
        }

        internal string Wrap(string interval, int size, int tick, int committed, int observed)
        {
            bool hasDoors = Changes.Exists(e => e.DoorBefore.HasValue);
            Validate(size, tick, committed, observed, hasDoors);
            if (Open.Count == 0 && Changes.Count == 0) return interval;
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Binding(interval));
                w.Write(size); w.Write(tick); w.Write(committed); w.Write(observed);
                w.Write(Open.Count);
                foreach (var s in Open)
                {
                    w.Write(s.Id); w.Write(s.Cell); w.Write(s.X);
                    w.Write(s.Limit); w.Write(s.Left); w.Write(s.Right);
                }
                w.Write(Changes.Count);
                foreach (var e in Changes)
                {
                    w.Write(e.Tick); w.Write(e.After); w.Write(e.Id); w.Write(e.Cell);
                    w.Write(e.DoorBefore.HasValue ? (byte)(2 + (e.DoorBefore.Value ? 1 : 0)) : (byte)(e.X ? 1 : 0));
                    w.Write(e.Limit);
                }
                w.Write(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
                return (hasDoors ? "R4|" : "R3|") + Convert.ToBase64String(stream.GetBuffer(), 0, checked((int)stream.Length)) + "|" + interval;
            }
        }

        internal static RecoveryVentHistory Unwrap(ref string interval, int size, int tick)
        {
            var result = new RecoveryVentHistory();
            Need(size > 0 && tick >= 0 && interval != null);
            if (interval.StartsWith("R2|", StringComparison.Ordinal)) return result;
            bool allowDoors = interval.StartsWith("R4|", StringComparison.Ordinal);
            Need(allowDoors || interval.StartsWith("R3|", StringComparison.Ordinal));
            int split = interval.IndexOf('|', 3);
            long maxItems = Math.Min(int.MaxValue, size * (tick + 2L));
            Need(split > 3 && split - 3 <= 4 * ((90 + 21 * maxItems) / 3) &&
                Base64.IsValid(interval.AsSpan(3, split - 3)));
            var bytes = Convert.FromBase64String(interval.Substring(3, split - 3));
            int length = bytes.Length - 32;
            Need(length >= 56 && SHA256.HashData(bytes.AsSpan(0, length)).AsSpan().SequenceEqual(bytes.AsSpan(length)));
            string inner = interval.Substring(split + 1);
            using (var stream = new MemoryStream(bytes, 0, length, false))
            using (var r = new BinaryReader(stream))
            {
                bool Axis() { byte b = r.ReadByte(); Need(b <= 1); return b == 1; }
                Need(r.ReadBytes(32).AsSpan().SequenceEqual(Binding(inner)) && r.ReadInt32() == size && r.ReadInt32() == tick);
                int committed = r.ReadInt32(), observed = r.ReadInt32(), count = r.ReadInt32();
                Need((uint)count <= size && 21L * count + 4 <= length - stream.Position);
                for (int i = 0; i < count; i++)
                    result.Open.Add((r.ReadInt32(), r.ReadInt32(), Axis(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                int commands = r.ReadInt32();
                Need(commands >= 0 && (commands > 0 || count > 0) && commands <= size * (observed - (long)committed + 1) &&
                    21L * commands == length - stream.Position);
                for (int i = 0; i < commands; i++)
                {
                    int commandTick = r.ReadInt32(), after = r.ReadInt32(), id = r.ReadInt32(), cell = r.ReadInt32();
                    byte axis = r.ReadByte();
                    Need(axis <= (allowDoors ? 3 : 1));
                    bool? doorBefore = axis >= 2 ? axis == 3 : (bool?)null;
                    result.Changes.Add((commandTick, after, id, cell, axis == 1, r.ReadSingle(), doorBefore));
                }
                result.Validate(size, tick, committed, observed, allowDoors);
                result.savedStart = committed;
                result.savedEnd = observed;
                interval = inner;
                return result;
            }
        }
    }
}
#endif
