#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        // The Recovery owner supplies the verified map and last represented tick.
#if !RW17
        // Only a Recovery map holds explosion inputs.
        private const bool heldExplosion = false;
#endif
        private int partialMapId => map.uniqueID;
        private int partialAnchor = -1;
        private bool PartialOwnerReady() => installingRecovery &&
            (SettledPartialInputs() || SettledPartialInputs(true));
        private bool SettledPartialInputs(bool general = false) => ordinaryCycleFailure == null &&
            !boundedLaunchActive && !masksDirty && !ductTopologyDirty && !explosionSimulationRequested &&
            !temporalPatchManager.Active && !temporalPatchManager.UseGlobalSubcycling &&
            simulationTask == null && patchSimulationTask == null && gasManager.PendingGasTask == null &&
            !gasManager.HasPendingDuctGas && !gasManager.PauseHasMoverTransfers && completedAirMoverTransfers.Count == 0 &&
            CurrentBoundedDomain(general) == (general ? Simulation.AffineCycleAdmission.MapKind.GeneralDuct :
                Simulation.AffineCycleAdmission.MapKind.FullFan);

        const int PartialInterval = 6, PartialMagic = 0x31534F41, CompactPartialMagic = 0x32534F41;
        const int OxygenPartialMagic = 0x33534F41, ReleasePartialMagic = 0x34534F41, OxygenCellBytes = 4 * sizeof(int);
        const int OxygenOperationsPartialMagic = 0x36534F41, OxygenOperationBytes = sizeof(int) + 2 * sizeof(float);
        // The operations layout followed by queued velocity impulses.
        // Written only when an impulse is open, so other tails keep their older magic.
        const int VelocityPartialMagic = 0x37534F41, VelocityCellBytes = 3 * sizeof(int);
        const int PartialHeaderBytes = 7 * sizeof(int);
        const int DigestBytes = 32, MaxKeyBytes = 128, PartialCellBytes = 3 * sizeof(int);
        static readonly Encoding PartialEncoding = new UTF8Encoding(false, true);
        bool partialRestored;
        bool installingRecovery;

        static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

        static bool ValidSourceKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try { return PartialEncoding.GetByteCount(key) <= MaxKeyBytes; }
            catch (EncoderFallbackException) { return false; }
        }

        string PartialRefusal(int tick, bool allowAmbient = false, bool includeBoundary = false, bool restoring = false,
            bool ambientSources = false)
        {
            if ((!Find.TickManager.Paused && !(restoring && installingRecovery)) || tick != CurrentGameTick || partialAnchor < 0 ||
                tick < partialAnchor || (!includeBoundary && tick == partialAnchor) || tick - partialAnchor >= PartialInterval) return "clock";
            if (!PartialOwnerReady()) return "owner";
            return AdditiveRefusal(partialAnchor, tick, allowAmbient, restoring, allowSources: allowAmbient || ambientSources);
        }

        // Both producer locks and a stable mask are required. No worker
        // fields, pending deltas, or save authorization are acquired here.
        bool AdditiveInputsReady(int anchor, int tick) => AdditiveRefusal(anchor,tick) == null;

        // Ambient (Recovery) codecs also carry queued velocity impulses and
        // source oxygen and target wind.
        string AdditiveRefusal(int anchor, int tick, bool allowAmbient = false, bool allowMissingBuffers = false,
            bool replacingLegacyOxygen = false, bool allowSources = false)
        {
            allowSources |= allowAmbient;
            // Restore and first reservation can supply absent channels after
            // validation. An existing buffer must always have the right size.
            if ((incomingTemperatureDeltas == null ? !allowMissingBuffers : incomingTemperatureDeltas.Length != engine.Size) ||
                (incomingMoistureDeltas == null ? !allowMissingBuffers : incomingMoistureDeltas.Length != engine.Size) ||
                engine.ObstacleMask?.Length != engine.Size || continuousSources.Count > 1024) return "input shape or count";
            var pending = new List<string>();
            void CheckChannel(string name, float[] values)
            {
                if (values == null) return;
                if (values.Length != engine.Size) { pending.Add(name + " shape"); return; }
                int first = Array.FindIndex(values, v => Bits(v) != 0);
                if (first >= 0)
                    pending.Add($"{name} count={values.Count(v => Bits(v) != 0)} first={first} value={values[first]:R} mask={engine.ObstacleMask[first]:R}");
            }
            if (!allowAmbient)
            {
                CheckChannel("mist",incomingMistDeltas);
                CheckChannel("mixWeight",incomingMixWeight);
                CheckChannel("mixHeat",incomingMixHeat);
                if (pendingPointVolumes.Count!=0) pending.Add("point volumes");
            }
            else
            {
                if ((incomingMixWeight==null)!=(incomingMixHeat==null) ||
                    (incomingMixWeight!=null && (incomingMixWeight.Length!=engine.Size || incomingMixHeat.Length!=engine.Size)) ||
                    (incomingMistDeltas!=null && incomingMistDeltas.Length!=engine.Size)) return "release shape";
                foreach (var point in pendingPointVolumes)
                    if (!ValidPoint(point.Key,point.Value)) return "invalid point volume " + point.Key;
            }
            CheckChannel("ground",incomingGroundTemperatureDeltas);
            if (!allowSources)
            {
                CheckChannel("windX",incomingVelocityXDeltas);
                CheckChannel("windZ",incomingVelocityZDeltas);
            }
            else if ((incomingVelocityXDeltas != null && incomingVelocityXDeltas.Length != engine.Size) ||
                (incomingVelocityZDeltas != null && incomingVelocityZDeltas.Length != engine.Size)) return "velocity shape";
            CheckChannel("pressure",incomingPressureDeltas);
            if (!allowAmbient) CheckChannel("oxygen",incomingOxygenDeltas);
            else if (incomingOxygenDeltas != null && incomingOxygenDeltas.Length != engine.Size) return "oxygen shape";
            if (incomingOxygenOperations?.Count > 0 &&
                (!allowAmbient || !incomingOxygenOperations.All(ValidOxygenOperation))) return "oxygen operations" + OxygenOperationRefusal(allowAmbient);
            // Held explosion inputs belong to the Legacy handoff.
            if (!heldExplosion)
            {
                CheckChannel("explosionX",incomingExplosionVelocityX);
                CheckChannel("explosionZ",incomingExplosionVelocityZ);
                CheckChannel("explosionPressure",incomingExplosionPressureResidue);
            }
            if (pending.Count != 0) return string.Join(", ",pending);
            for (int i = 0; i < engine.Size; i++)
            {
                if (allowAmbient && ReleaseCell(i) &&
                    !ValidRelease(i,incomingMistDeltas?[i] ?? 0f,incomingMixWeight?[i] ?? 0f,incomingMixHeat?[i] ?? 0f))
                    return "invalid release " + i;
                float t = incomingTemperatureDeltas?[i] ?? 0f, m = incomingMoistureDeltas?[i] ?? 0f;
                float o = replacingLegacyOxygen ? 0f : incomingOxygenDeltas?[i] ?? 0f;
                float vx = allowSources ? incomingVelocityXDeltas?[i] ?? 0f : 0f;
                float vz = allowSources ? incomingVelocityZDeltas?[i] ?? 0f : 0f;
                if (!IsFinite(t) || !IsFinite(m) || !IsFinite(o) || !IsFinite(vx) || !IsFinite(vz) ||
                    !IsFinite(engine.ObstacleMask[i])) return "invalid input cell " + i;
            }

            var owners = new Dictionary<int, Thing>();
            var keys = new HashSet<(int, string)>();
            // The first refusal decides; later sources are inspected only to
            // name every offender in the diagnostic. Admission is unchanged.
            string refusal = null;
            Dictionary<string, int> offenders = null;
            void Refuse(string reason, Thing who)
            {
                if (refusal == null) refusal = reason;
                if (offenders == null) offenders = new Dictionary<string, int>();
                string kind = who == null ? "missing owner" : OwnerKind(who);
                offenders[kind] = offenders.TryGetValue(kind, out int n) ? n + 1 : 1;
            }
            foreach (var entry in continuousSources)
            {
                var source = entry.Value;
                if (source == null) return "missing source";
                var owner = source.Owner;
                int cell = source.CellIndex;
                if (owner == null || owner.Destroyed || !owner.Spawned || owner.Map != map ||
                    !AreSourceRatesFinite(source.RatesPerTick) || source.LastAppliedTick < anchor ||
                    source.LastAppliedTick > tick || (uint)cell >= engine.Size || engine.ObstacleMask[cell] <= 0 ||
                    (long)owner.Position.x + source.OwnerOffsetX != cell % engine.Width ||
                    (long)owner.Position.z + source.OwnerOffsetZ != cell / engine.Width ||
                    (source.LastAppliedTick > anchor &&
                        source.LastApplicationDeltaTicks > source.LastAppliedTick - anchor))
                {
                    Refuse($"source owner or cursor {entry.Key} ({(owner == null ? "no owner" : owner.ToString())}, cell {cell}, " +
                        $"applied {source.LastAppliedTick}, anchor {anchor}, tick {tick})", owner);
                    continue;
                }
                var rates = source.RatesPerTick;
                bool identity = entry.Key <= 0 || source.Id != entry.Key || owner.thingIDNumber <= 0 ||
                    !ValidSourceKey(source.SourceKey) ||
                    !keys.Add((owner.thingIDNumber, source.SourceKey)) ||
                    (owners.TryGetValue(owner.thingIDNumber, out var prior) && prior != owner) ||
                    source.PatchLastAppliedTick != source.LastAppliedTick || source.LastApplicationDeltaTicks < 0 ||
                    source.LastApplicationDeltaTicks > PartialInterval;
                string channels = UnsupportedSourceChannels(rates, allowSources);
                if (identity || channels != null)
                {
                    Refuse($"source identity or channels {entry.Key} ({owner}, key {source.SourceKey}, cell {cell}: " +
                        (identity ? "identity/cursor" : "") + (identity && channels != null ? "; " : "") + channels + ")", owner);
                    continue;
                }
                owners[owner.thingIDNumber] = owner;
            }
            if (refusal == null) return null;
            int total = 0;
            foreach (var n in offenders.Values) total += n;
            var byKind = new List<string>();
            foreach (var pair in offenders) byKind.Add(pair.Key + "=" + pair.Value);
            byKind.Sort(StringComparer.Ordinal);
            return refusal + $"; {total} unsupported source(s): " + string.Join(", ", byKind);
        }

        // Diagnostic only. Owner kind without the instance id.
        static string OwnerKind(Thing owner)
        {
            string id = owner.ToString() ?? "";
            int end = id.Length;
            while (end > 0 && char.IsDigit(id[end - 1])) end--;
            return end == 0 ? id : id.Substring(0, end);
        }

        // Channels the interval cut cannot carry; null when only heat and moisture,
        // plus oxygen and target wind for the Recovery cut.
        static string UnsupportedSourceChannels(AtmosphereSourceRates rates, bool recoveryChannels = false)
        {
            var list = new List<string>();
            if (rates.GroundTemperaturePerTick != 0f) list.Add("ground=" + rates.GroundTemperaturePerTick.ToString("R"));
            if (rates.MistPerTick != 0f) list.Add("mist=" + rates.MistPerTick.ToString("R"));
            if (rates.WindPerTick.x != 0f || rates.WindPerTick.y != 0f)
                list.Add($"wind=({rates.WindPerTick.x:R},{rates.WindPerTick.y:R})");
            if (rates.PressurePerTick != 0f) list.Add("pressure=" + rates.PressurePerTick.ToString("R"));
            if (rates.OxygenPercentPerTick != 0f && !recoveryChannels) list.Add("oxygen=" + rates.OxygenPercentPerTick.ToString("R"));
            if (recoveryChannels) return list.Count == 0 ? null : string.Join(" ", list);
            if (rates.MaintainTargetWind) list.Add("maintainTargetWind");
            if (rates.TargetWind.x != 0f || rates.TargetWind.y != 0f)
                list.Add($"targetWind=({rates.TargetWind.x:R},{rates.TargetWind.y:R})");
            if (rates.TargetWindBlendPerTick != 0f)
                list.Add("targetWindBlend=" + rates.TargetWindBlendPerTick.ToString("R") +
                    (rates.MaintainTargetWind ? "" : " (inactive: maintainTargetWind off)"));
            return list.Count == 0 ? null : string.Join(" ", list);
        }

        bool IntervalCellOpen(int cell) => (uint)cell < engine.Size &&
            IsFinite(engine.ObstacleMask[cell]) && engine.ObstacleMask[cell] > 0f;

        bool ValidPoint(int cell,float volume) => IntervalCellOpen(cell) && IsFinite(volume);

        // An additive point input (temperature,
        // moisture, additive oxygen, velocity impulse) stays valid when its
        // cell was blocked after it was queued (a door closed on a pawn).
        // It is applied as Legacy does: added to the cell, velocity scaled by
        // the live mask (so dropped). Releases, mixing and device targets
        // still need an open cell (ValidPoint).
        bool ValidAdditiveCell(int cell,float value) => (uint)cell < (uint)engine.Size && IsFinite(value);

        bool ValidRelease(int cell,float mist,float weight,float heat) =>
            ValidPoint(cell,mist) && IsFinite(weight) && weight>=0f && IsFinite(heat) &&
            (weight==0f ? heat==0f : IsFinite(heat/weight)) && (Bits(mist)|Bits(weight)|Bits(heat))!=0;

        bool ReleaseCell(int i) => (Bits(incomingMistDeltas?[i] ?? 0f) | Bits(incomingMixWeight?[i] ?? 0f) |
            Bits(incomingMixHeat?[i] ?? 0f))!=0;

        // Point volumes travel with their thermal mix and mist. They retain producer
        // iteration order because the normal preparation enumerates the dictionary.
        sealed class ReleaseInputs
        {
            public float[] Mist, Weight, Heat;
            public readonly Dictionary<int,float> Points = new Dictionary<int,float>();
        }

        ReleaseInputs ReadReleases(BinaryReader reader, bool allowEmpty)
        {
            int count=reader.ReadInt32();
            if ((uint)count>engine.Size) return null;
            var result=new ReleaseInputs();
            if (count>0)
            {
                result.Mist=new float[engine.Size];
                result.Weight=new float[engine.Size];
                result.Heat=new float[engine.Size];
            }
            int previous=-1;
            for (int k=0;k<count;k++)
            {
                int cell=reader.ReadInt32();
                float mist=reader.ReadSingle(), weight=reader.ReadSingle(), heat=reader.ReadSingle();
                if (cell<=previous || !ValidRelease(cell,mist,weight,heat)) return null;
                result.Mist[cell]=mist;
                result.Weight[cell]=weight;
                result.Heat[cell]=heat;
                previous=cell;
            }
            int points=reader.ReadInt32();
            if ((uint)points>engine.Size || (!allowEmpty && count==0 && points==0)) return null;
            for (int k=0;k<points;k++)
            {
                int cell=reader.ReadInt32();
                float volume=reader.ReadSingle();
                if (!ValidPoint(cell,volume) || !result.Points.TryAdd(cell,volume)) return null;
            }
            return result;
        }

        static long OxygenOperationsBytes(List<OxygenOperation> operations) =>
            sizeof(int) + (long)(operations?.Count ?? 0) * OxygenOperationBytes;

        static void WriteOxygenOperations(BinaryWriter writer, List<OxygenOperation> operations)
        {
            writer.Write(operations?.Count ?? 0);
            if (operations == null) return;
            foreach (var operation in operations)
            {
                writer.Write(operation.Cell);
                writer.Write(operation.Value);
                writer.Write(operation.Fraction);
            }
        }

        bool ReadOxygenOperations(BinaryReader reader, long byteLimit, out List<OxygenOperation> operations)
        {
            operations = null;
            var stream = reader.BaseStream;
            byteLimit = Math.Min(byteLimit, stream.Length - stream.Position);
            if (byteLimit < sizeof(int)) return false;
            int count = reader.ReadInt32();
            if (count < 0 || sizeof(int) + (long)count * OxygenOperationBytes > byteLimit) return false;
            if (count == 0) return true;
            var restored = new List<OxygenOperation>(count);
            for (int i = 0; i < count; i++)
            {
                var operation = new OxygenOperation(reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle());
                if (!ValidOxygenOperation(operation)) return false;
                restored.Add(operation);
            }
            operations = restored;
            return true;
        }

        static bool IsCompactPartialMagic(int magic) => magic == CompactPartialMagic || magic == OxygenPartialMagic ||
            magic == ReleasePartialMagic || magic == OxygenOperationsPartialMagic || magic == VelocityPartialMagic;

        bool VelocityCell(int i) => (Bits(incomingVelocityXDeltas?[i] ?? 0f) | Bits(incomingVelocityZDeltas?[i] ?? 0f)) != 0;

        static bool ReadSourceKey(BinaryReader reader, string expected)
        {
            int length = reader.ReadUInt16();
            return length > 0 && length <= MaxKeyBytes && length <= reader.BaseStream.Length - reader.BaseStream.Position &&
                PartialEncoding.GetString(reader.ReadBytes(length)) == expected;
        }

        static byte[] SealPayload(byte[] body) => body.Concat(SHA256.HashData(body)).ToArray();

        int PartialMaskByteCount => (int)((engine.Size + 7L) / 8);

        // Only exact +0/+1 masks have a bitset representation. Padding bits are zero.
        int PartialMaskBits(int firstCell)
        {
            int bits = 0, count = Math.Min(8, engine.Size - firstCell);
            for (int bit = 0; bit < count; bit++)
            {
                int mask = Bits(engine.ObstacleMask[firstCell + bit]);
                if (mask == Bits(1f)) bits |= 1 << bit;
                else if (mask != 0) return -1;
            }
            return bits;
        }

        byte[] PackPartialMask(bool oxygen, out int changedCells)
        {
            changedCells = 0;
            for (int i = 0; i < engine.Size; i++)
                if ((Bits(incomingTemperatureDeltas[i]) | Bits(incomingMoistureDeltas[i]) |
                    (oxygen ? Bits(incomingOxygenDeltas?[i] ?? 0f) : 0)) != 0) changedCells++;
            if (PartialMaskByteCount + sizeof(int) + changedCells * (long)(oxygen ? OxygenCellBytes : PartialCellBytes) >= engine.Size * (long)PartialCellBytes)
                return null;

            var mask = new byte[PartialMaskByteCount];
            for (int i = 0; i < mask.Length; i++)
            {
                int bits = PartialMaskBits(i * 8);
                if (bits < 0) return null;
                mask[i] = (byte)bits;
            }
            return mask;
        }

        // Bind the sparse rounding state to both the exact Scribe byte grid and
        // the sealed interval. Diffusion overwrites the scratch interior before
        // swapping buffers, but the scratch border can reappear after a swap.
        const int ResidualMagic = 0x35534F41;
        bool OxygenBorder(int i) => i<engine.Width || i>=engine.Size-engine.Width ||
            i%engine.Width==0 || i%engine.Width==engine.Width-1;

        byte[] WrapOxygen(byte[] interval)
        {
            if (interval==null || !engine.PausedOxygenShape() || engine.Oxygen.Read.Any(x=>x>100)) return null;
            using (var stream=new MemoryStream())
            using (var writer=new BinaryWriter(stream))
            {
                writer.Write(ResidualMagic);
                writer.Write(interval.Length);
                writer.Write(interval);
                writer.Write(SHA256.HashData(engine.Oxygen.Read));
                for (int plane=0;plane<2;plane++)
                {
                    long start=stream.Position;
                    writer.Write(0);
                    int count=0;
                    for (int i=0;i<engine.Size;i++)
                    {
                        if (plane==1 && !OxygenBorder(i)) continue;
                        float value=engine.PausedOxygenResidual(i,plane==1);
                        if (Bits(value)==0) continue;
                        if (!IsFinite(value) || Math.Abs(value)>.5f) return null;
                        writer.Write(i);
                        writer.Write(value);
                        count++;
                    }
                    stream.Position=start;
                    writer.Write(count);
                    stream.Position=stream.Length;
                }
                return stream.Length+DigestBytes<=750113 ? SealPayload(stream.ToArray()) : null;
            }
        }

        bool RestoreOxygen(byte[] bytes,int tick, bool includeBoundary)
        {
            if (bytes.Length>750113 || bytes.Length<80 || !engine.PausedOxygenShape() ||
                engine.Oxygen.Read.Any(x=>x>100) ||
                !SHA256.HashData(bytes.AsSpan(0,bytes.Length-DigestBytes)).AsSpan()
                    .SequenceEqual(bytes.AsSpan(bytes.Length-DigestBytes))) { partialWindowRefusal="oxygen residual: size, paused shape, range or digest"; return false; }
            for (int i=0;i<engine.Size;i++)
                if (Bits(engine.PausedOxygenResidual(i))!=0 ||
                    (OxygenBorder(i) && Bits(engine.PausedOxygenResidual(i,true))!=0)) { partialWindowRefusal=$"oxygen residual: live residual already present at {i}"; return false; }

            using (var stream=new MemoryStream(bytes,0,bytes.Length-DigestBytes,false))
            using (var reader=new BinaryReader(stream))
            {
                if (reader.ReadInt32()!=ResidualMagic) { partialWindowRefusal="oxygen residual: magic"; return false; }
                int length=reader.ReadInt32();
                if (length<4 || length>stream.Length-stream.Position-DigestBytes-8) { partialWindowRefusal="oxygen residual: length"; return false; }
                byte[] interval=reader.ReadBytes(length);
                int magic=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(interval);
                if (!IsCompactPartialMagic(magic) ||
                    !reader.ReadBytes(DigestBytes).SequenceEqual(SHA256.HashData(engine.Oxygen.Read))) { partialWindowRefusal="oxygen residual: inner magic or live oxygen field digest differs from save"; return false; }
                var live=new float[engine.Size];
                var scratch=new float[engine.Size];
                for (int plane=0;plane<2;plane++)
                {
                    if (stream.Length-stream.Position<4) { partialWindowRefusal="oxygen residual: plane header"; return false; }
                    int count=reader.ReadInt32(), previous=-1;
                    if ((uint)count>engine.Size || count*8L>stream.Length-stream.Position) { partialWindowRefusal="oxygen residual: plane count"; return false; }
                    for (int k=0;k<count;k++)
                    {
                        int i=reader.ReadInt32();
                        float value=reader.ReadSingle();
                        if (i<=previous || i>=engine.Size || (plane==1 && !OxygenBorder(i)) ||
                            Bits(value)==0 || !IsFinite(value) || Math.Abs(value)>.5f) { partialWindowRefusal=$"oxygen residual: plane {plane} cell {i} value {value}"; return false; }
                        (plane==0 ? live : scratch)[i]=value;
                        previous=i;
                    }
                }
                if (stream.Position!=stream.Length) { partialWindowRefusal="oxygen residual: trailing bytes"; return false; }
                if (!RestorePartialWindow(interval,tick,true,includeBoundary)) return false;
                engine.InstallPausedOxygen(live,scratch);
                return true;
            }
        }

        // Both locks stay held while the paused map's accepted inputs are copied.
        // The map's committed fields, graph and other producers belong to its outer save owner.
        byte[] CapturePartialWindow(int tick, bool compact = false, bool allowAmbient = false, bool withResiduals = false, bool includeBoundary = false)
        {
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                if (PartialRefusal(tick, allowAmbient, includeBoundary) != null || (withResiduals && (!allowAmbient || !compact))) return null;
                return EncodePartialWindow(tick, partialAnchor, compact, allowAmbient, withResiduals);
            }
        }

        // The caller holds both producer locks and verified ownership and time.
        private byte[] EncodePartialWindow(int tick, int anchor, bool compact, bool allowAmbient, bool withResiduals)
        {
            int releases=allowAmbient ? Enumerable.Range(0,engine.Size).Count(ReleaseCell) : 0;
            int velocities = allowAmbient ? Enumerable.Range(0, engine.Size).Count(VelocityCell) : 0;
            bool hasOperations = allowAmbient && incomingOxygenOperations?.Count > 0;
            bool release=releases>0 || pendingPointVolumes.Count>0;
            bool oxygen = velocities > 0 || hasOperations || release || (allowAmbient && incomingOxygenDeltas != null && incomingOxygenDeltas.Any(x => Bits(x) != 0));
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, PartialEncoding))
            {
                int changedCells = 0;
                byte[] mask = compact ? PackPartialMask(oxygen, out changedCells) : null;
                // An oxygen window must fit the existing maximum. Never fall back to a lossy older schema.
                if ((oxygen || withResiduals) && mask == null) return null;
                int magic = velocities > 0 ? VelocityPartialMagic : hasOperations ? OxygenOperationsPartialMagic : release ? ReleasePartialMagic :
                    oxygen ? OxygenPartialMagic : mask == null ? PartialMagic : CompactPartialMagic;
                foreach (int value in new[] { magic,
                    partialMapId, engine.Width, engine.Height,
                    tick, anchor, continuousSources.Count }) writer.Write(value);
                if (mask != null)
                {
                    // Compact cell data stores the mask, then ordered (cell, heat, moisture[, oxygen]) records.
                    writer.Write(mask);
                    writer.Write(changedCells);
                }
                for (int i = 0; i < engine.Size; i++)
                {
                    int t = Bits(incomingTemperatureDeltas[i]), m = Bits(incomingMoistureDeltas[i]);
                    int o = oxygen ? Bits(incomingOxygenDeltas?[i] ?? 0f) : 0;
                    if (mask != null && (t | m | o) == 0) continue;
                    writer.Write(mask == null ? Bits(engine.ObstacleMask[i]) : i);
                    writer.Write(t);
                    writer.Write(m);
                    if (oxygen) writer.Write(o);
                }
                if (release || hasOperations || velocities > 0)
                {
                    long operationsBytes = hasOperations || velocities > 0 ? OxygenOperationsBytes(incomingOxygenOperations) : 0;
                    long velocityBytes = velocities > 0 ? sizeof(int) + (long)VelocityCellBytes * velocities : 0;
                    if (stream.Position - PartialHeaderBytes + 8L + 16L * releases + 8L * pendingPointVolumes.Count + operationsBytes +
                        velocityBytes >= engine.Size*(long)PartialCellBytes) return null;
                    writer.Write(releases);
                    for (int i=0;i<engine.Size;i++)
                    {
                        if (!ReleaseCell(i)) continue;
                        writer.Write(i);
                        writer.Write(incomingMistDeltas?[i] ?? 0f);
                        writer.Write(incomingMixWeight?[i] ?? 0f);
                        writer.Write(incomingMixHeat?[i] ?? 0f);
                    }
                    writer.Write(pendingPointVolumes.Count);
                    foreach (var point in pendingPointVolumes) { writer.Write(point.Key); writer.Write(point.Value); }
                    // The oxygen cell channel remains the historical additive prefix.
                    if (hasOperations || velocities > 0) WriteOxygenOperations(writer, incomingOxygenOperations);
                    if (velocities > 0)
                    {
                        writer.Write(velocities);
                        for (int i = 0; i < engine.Size; i++)
                        {
                            if (!VelocityCell(i)) continue;
                            writer.Write(i);
                            writer.Write(Bits(incomingVelocityXDeltas?[i] ?? 0f));
                            writer.Write(Bits(incomingVelocityZDeltas?[i] ?? 0f));
                        }
                    }
                }
                // Preserve registry order since float additions to a shared cell are ordered.
                foreach (var source in continuousSources.Values)
                {
                    foreach (int value in new[] { source.Id, source.Owner.thingIDNumber, source.CellIndex,
                        source.OwnerOffsetX, source.OwnerOffsetZ, Bits(source.RatesPerTick.TemperaturePerTick),
                        Bits(source.RatesPerTick.MoisturePerTick), source.LastAppliedTick,
                        source.PatchLastAppliedTick, source.LastApplicationDeltaTicks }) writer.Write(value);
                    byte[] key = PartialEncoding.GetBytes(source.SourceKey);
                    writer.Write((ushort)key.Length);
                    writer.Write(key);
                }
                var interval=SealPayload(stream.ToArray());
                return withResiduals ? WrapOxygen(interval) : interval;
            }
        }

        bool ReadPartialCells(BinaryReader reader, bool compact, float[] temperature, float[] moisture, float[] oxygen)
        {
            int count = engine.Size;
            if (compact)
            {
                for (int i = 0; i < PartialMaskByteCount; i++)
                    if (reader.ReadByte() != PartialMaskBits(i * 8)) { partialCellRefusal = $"obstacle mask byte {i}"; return false; }
                count = reader.ReadInt32();
                if ((uint)count > (uint)engine.Size ||
                    PartialMaskByteCount + sizeof(int) + count * (long)(oxygen == null ? PartialCellBytes : OxygenCellBytes) >= engine.Size * (long)PartialCellBytes)
                    return false;
            }

            int previous = -1;
            for (int i = 0; i < count; i++)
            {
                int maskOrCell = reader.ReadInt32();
                int cell = compact ? maskOrCell : i;
                if (compact && ((uint)cell >= (uint)engine.Size || cell <= previous)) return false;
                if (!compact && maskOrCell != Bits(engine.ObstacleMask[cell])) { partialCellRefusal = $"{cell} obstacle mask"; return false; }
                int tBits = reader.ReadInt32(), mBits = reader.ReadInt32();
                int oBits = oxygen == null ? 0 : reader.ReadInt32();
                if (compact && (tBits | mBits | oBits) == 0) return false;
                float o = BitConverter.Int32BitsToSingle(oBits);
                float t = BitConverter.Int32BitsToSingle(tBits), m = BitConverter.Int32BitsToSingle(mBits);
                if (!IsFinite(t) || !IsFinite(m) || !IsFinite(o))
                { partialCellRefusal = $"{cell} value not finite"; return false; }
                temperature[cell] = t;
                moisture[cell] = m;
                if (oxygen != null) oxygen[cell] = o;
                previous = cell;
            }
            return true;
        }

        private string partialWindowRefusal, partialCellRefusal = "other cell record";
        bool RestorePartialWindow(byte[] payload, int tick, bool allowAmbient = false, bool includeBoundary = false)
        {
            lock (continuousSourcesLock)
            lock (incomingDeltasLock)
            {
                // Diagnostic only: the first gate's reason; later
                // payload mismatches are reported as such.
                partialWindowRefusal = partialRestored ? "already restored" :
                    PartialRefusal(tick, includeBoundary: includeBoundary, restoring: true, ambientSources: allowAmbient) ??
                    (payload == null || payload.Length < DigestBytes ? "missing payload" :
                    incomingVelocityXDeltas?.Any(v => Bits(v) != 0) == true || incomingVelocityZDeltas?.Any(v => Bits(v) != 0) == true
                        ? "pending velocity deltas" : null);
                if (partialWindowRefusal != null) return false;
                partialWindowRefusal = "payload or source state differs from the saved window";
                if (allowAmbient && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(payload)==ResidualMagic)
                    return payload.Length<=750113 && RestoreOxygen((byte[])payload.Clone(),tick,includeBoundary);
                if (payload.Length > PartialHeaderBytes + engine.Size * (long)PartialCellBytes +
                        continuousSources.Count * (10L * sizeof(int) + MaxKeyBytes + 2) + DigestBytes ||
                    (incomingOxygenDeltas != null && incomingOxygenDeltas.Any(v => Bits(v) != 0)) ||
                    incomingTemperatureDeltas?.Any(v => Bits(v) != 0) == true || incomingMoistureDeltas?.Any(v => Bits(v) != 0) == true)
                    { partialWindowRefusal = "payload too large or pending incoming deltas"; return false; }

                byte[] snapshot = (byte[])payload.Clone();
                int bodySize = snapshot.Length - DigestBytes;
                if (!SHA256.HashData(snapshot.AsSpan(0, bodySize)).AsSpan().SequenceEqual(snapshot.AsSpan(bodySize)))
                    { partialWindowRefusal = "payload digest"; return false; }
                var temperature = new float[engine.Size];
                var moisture = new float[engine.Size];
                float[] oxygen = null;
                ReleaseInputs releases = null;
                List<OxygenOperation> operations = null;
                List<(int cell, float vx, float vz)> velocity = null;
                var cursors = new List<(ContinuousSource Source, int Tick, int Delta)>();
                try
                {
                    using (var stream = new MemoryStream(snapshot, 0, bodySize, false))
                    using (var reader = new BinaryReader(stream, PartialEncoding))
                    {
                        int magic = reader.ReadInt32();
                        bool hasVelocity = magic == VelocityPartialMagic;
                        bool hasOperations = magic == OxygenOperationsPartialMagic || hasVelocity;
                        if (allowAmbient && (magic == OxygenPartialMagic || magic == ReleasePartialMagic || hasOperations))
                            oxygen = new float[engine.Size];
                        if ((magic != PartialMagic && magic != CompactPartialMagic && oxygen == null) ||
                            reader.ReadInt32() != partialMapId ||
                            reader.ReadInt32() != engine.Width || reader.ReadInt32() != engine.Height ||
                            reader.ReadInt32() != tick || reader.ReadInt32() != partialAnchor ||
                            reader.ReadInt32() != continuousSources.Count) { partialWindowRefusal = "header (magic/map/size/tick/anchor/source count)"; return false; }
                        if (!ReadPartialCells(reader, magic != PartialMagic, temperature, moisture, oxygen) ||
                            (magic == OxygenPartialMagic && !oxygen.Any(v => Bits(v) != 0))) { partialWindowRefusal = "cell records at " + partialCellRefusal; return false; }
                        if (magic == ReleasePartialMagic || hasOperations)
                        {
                            releases = ReadReleases(reader, hasOperations);
                            long remaining = engine.Size * (long)PartialCellBytes - (stream.Position - PartialHeaderBytes);
                            if (releases == null || remaining <= 0) { partialWindowRefusal = "releases"; return false; }
                            if (hasOperations && (!ReadOxygenOperations(reader, remaining - 1, out operations) ||
                                (operations == null && !hasVelocity)))
                                { partialWindowRefusal = "oxygen operations"; return false; }
                            if (hasVelocity)
                            {
                                int count = reader.ReadInt32(), previous = -1;
                                if (count <= 0 || count > engine.Size ||
                                    (long)count * VelocityCellBytes > stream.Length - stream.Position) { partialWindowRefusal = "velocity count " + count; return false; }
                                velocity = new List<(int, float, float)>(count);
                                for (int k = 0; k < count; k++)
                                {
                                    int cell = reader.ReadInt32();
                                    float vx = BitConverter.Int32BitsToSingle(reader.ReadInt32());
                                    float vz = BitConverter.Int32BitsToSingle(reader.ReadInt32());
                                    if (cell <= previous || cell >= engine.Size || !ValidAdditiveCell(cell, vx) || !IsFinite(vz) ||
                                        (Bits(vx) | Bits(vz)) == 0) { partialWindowRefusal = $"velocity cell {cell} ({vx},{vz}) mask {engine.ObstacleMask[cell]}"; return false; }
                                    velocity.Add((cell, vx, vz));
                                    previous = cell;
                                }
                            }
                        }
                        // Saves written before CanonicalZeroRates can hold
                        // -0 here while the XML registry reloads +0. Treat the
                        // two zeros as equal; every other bit pattern must match.
                        int Rate(int bits) => bits == unchecked((int)0x80000000) ? 0 : bits;
                        foreach (var source in continuousSources.Values)
                        {
                            if (reader.ReadInt32() != source.Id || reader.ReadInt32() != source.Owner.thingIDNumber ||
                                reader.ReadInt32() != source.CellIndex || reader.ReadInt32() != source.OwnerOffsetX ||
                                reader.ReadInt32() != source.OwnerOffsetZ ||
                                Rate(reader.ReadInt32()) != Rate(Bits(source.RatesPerTick.TemperaturePerTick)) ||
                                Rate(reader.ReadInt32()) != Rate(Bits(source.RatesPerTick.MoisturePerTick))) { partialWindowRefusal = $"continuous source identity or rate: id {source.Id} owner {source.Owner?.thingIDNumber} cell {source.CellIndex} rates {source.RatesPerTick.TemperaturePerTick}/{source.RatesPerTick.MoisturePerTick}"; return false; }
                            int last = reader.ReadInt32(), patch = reader.ReadInt32(), delta = reader.ReadInt32();
                            if (last < partialAnchor || last > tick || patch != last || delta < 0 || delta > PartialInterval ||
                                (last > partialAnchor && delta > last - partialAnchor) ||
                                (source.LastAppliedTick != partialAnchor && source.LastAppliedTick != last) ||
                                !ReadSourceKey(reader, source.SourceKey)) { partialWindowRefusal = $"continuous source cursor or key: id {source.Id} last {last} patch {patch} delta {delta} applied {source.LastAppliedTick} anchor {partialAnchor} tick {tick}"; return false; }
                            cursors.Add((source, last, delta));
                        }
                        if (stream.Position != bodySize) { partialWindowRefusal = "trailing bytes"; return false; }
                    }
                }
                catch (Exception error) when (error is IOException || error is FormatException || error is DecoderFallbackException)
                {
                    { partialWindowRefusal = "read error: " + error.GetType().Name; return false; }
                }

                if (releases!=null)
                {
                    pendingPointVolumes.EnsureCapacity(releases.Points.Count);
                    foreach (var point in releases.Points) pendingPointVolumes.Add(point.Key,point.Value);
                    incomingMistDeltas=releases.Mist;
                    incomingMixWeight=releases.Weight;
                    incomingMixHeat=releases.Heat;
                }
                incomingTemperatureDeltas = temperature;
                incomingMoistureDeltas = moisture;
                if (oxygen != null) incomingOxygenDeltas = oxygen;
                incomingOxygenOperations = operations;
                if (velocity != null)
                {
                    EnsureBufferLocked(ref incomingVelocityXDeltas, engine.Size);
                    EnsureBufferLocked(ref incomingVelocityZDeltas, engine.Size);
                    foreach (var item in velocity)
                    {
                        incomingVelocityXDeltas[item.cell] = item.vx;
                        incomingVelocityZDeltas[item.cell] = item.vz;
                    }
                }
                foreach (var cursor in cursors)
                {
                    cursor.Source.LastAppliedTick = cursor.Source.PatchLastAppliedTick = cursor.Tick;
                    cursor.Source.LastApplicationDeltaTicks = cursor.Delta;
                }
                partialRestored = true;
                partialWindowRefusal = null;
                return true;
            }
        }
    }
}
#endif
