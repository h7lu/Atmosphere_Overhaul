#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class DuctNetwork
    {
        // Saved duct contents and delivery history of a settled graph while
        // Recovery owns the ducts. Original-cell deliveries have their own map
        // owner. Never serialize a second copy on the graph.
        private const int HistoryMaxBytes=1024*1024;
        private const int HistoryMaxSpecies=64;
        private const int HistoryVersion=1, GeneralHistoryVersion=2;
        private static readonly Encoding HistoryText=new UTF8Encoding(false,true);

        private static void HistoryNeed(bool ok,string reason)
        {
            if(!ok) throw new InvalidOperationException("Duct checkpoint: "+reason);
        }

        // Storage geometry, not an affine eligibility certificate. Disconnected
        // devices and empty port sets are representable here; their live solve
        // policy and numerical budgets remain the map owner's responsibility.
        internal bool GeneralBoundedHardware()
        {
            // A general owner may have no nodes while construction is in progress.
            // V1 and historical owners retain their nonempty hardware requirement.
            if (Width <= 0 || Height <= 0 || NodeCount > 1024 ||
                Fans.Length > 1024 || Grilles.Length > 1024 || Skies.Length != 0 ||
                NodeCell.Distinct().Count() != NodeCount ||
                NodeLayer.Any(l => l != LayerCommon && l != LayerDevice) ||
                NodeCell.Any(cell => (uint)cell >= (long)Width * Height)) return false;
            var ids = new HashSet<int>();
            var ports = new HashSet<int>();
            var fanCells = new HashSet<int>();
            foreach (var g in Grilles)
                if (g.Id <= 0 || !ids.Add(g.Id) || !g.Floor || g.Hidden ||
                    (uint)g.Port >= (long)Width * Height || (uint)g.Duct >= (long)Width * Height ||
                    !ports.Add(g.Port)) return false;
            foreach (var f in Fans)
                if (f.Id <= 0 || !ids.Add(f.Id) || f.Hidden ||
                    (uint)f.Cell >= (long)Width * Height || !fanCells.Add(f.Cell) ||
                    !((f.DirX == 0 && (f.DirZ == -1 || f.DirZ == 1)) ||
                      (f.DirZ == 0 && (f.DirX == -1 || f.DirX == 1)))) return false;
            return true;
        }

        internal bool GeneralActiveHardware(int maxPorts, bool requireTransportOwner = true)
        {
            if (!GeneralBoundedHardware() || requireTransportOwner && !BoundedOwnsTransport ||
                Grilles.Length > maxPorts) return false;
            for (int g = 0; g < Grilles.Length; g++)
            {
                int port = Grilles[g].Port;
                if (port % Width == 0 || port % Width == Width - 1 || port / Width == 0 ||
                    port / Width == Height - 1) return false;
                int key = GrilleKey[g], component = GrilleComponent[g];
                if (key == -1 && component == -1) continue;
                if ((uint)key >= (uint)KeyCount || (uint)component >= (uint)ComponentCount ||
                    KeyComponent[key] != component) return false;
            }
            for (int f = 0; f < Fans.Length; f++)
            {
                int chain = FanChain[f];
                if ((FanSign[f] != 1 && FanSign[f] != -1) ||
                    (chain != -1 && (uint)chain >= (uint)ChainCount)) return false;
            }
            return true;
        }

        // Only choose which exact decoder to invoke. The decoder still checks
        // the size, digest, version, every identity and canonical byte image.
        internal static bool IsGeneralHistory(string payload)
        {
            if (string.IsNullOrEmpty(payload) || payload.Length < 8 ||
                payload.Length > 4*((HistoryMaxBytes+2)/3)) return false;
            Span<byte> prefix = stackalloc byte[6];
            return Convert.TryFromBase64Chars(payload.AsSpan(0,8),prefix,out int count) && count >= 4 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(prefix) == GeneralHistoryVersion;
        }

        private void HistoryDomain(int mapId,int tick,bool settled,bool previewGives=false,bool general=false)
        {
            // Preserve the original profile guard and V1 byte layout. Only an
            // explicit general owner may request the counted device format.
            HistoryNeed(settled && BoundedOwnsTransport && mapId>=0 && tick>=0 && !Prepared &&
                (general ? GeneralBoundedHardware() :
                    StoppedComponentCount > 0 &&
                    Fans.Length==1 && Grilles.Length==4 && Skies.Length==0 &&
                    Fans[0].Id>0 && !Fans[0].Hidden && FanChain[0]>=0 && GrilleKey.All(k=>k>=0) &&
                    Grilles.All(g=>g.Id>0 && g.Id!=Fans[0].Id && g.Floor && !g.Hidden) &&
                    Grilles.Select(g=>g.Id).Distinct().Count()==4 && Grilles.Select(g=>g.Port).Distinct().Count()==4 &&
                    NodeCount>0 && NodeCount<=1024 && NodeCell.Distinct().Count()==NodeCount &&
                    NodeLayer.All(l=>l==LayerCommon || l==LayerDevice)) &&
                (previewGives || GasGiveCarry.Count==0),
                "unsupported owner, unsettled graph or uncollected gives");
            lock(GasLock) HistoryNeed(PendingGas.Count==0,"pending gas");
        }

        private IEnumerable<double[]> HistoryRows()
        {
            yield return NodeT; yield return NodeVapor; yield return NodeMist; yield return NodeOxygen;
            yield return NodePressureAbs; yield return NodeAmount;
            yield return GrilleQ; yield return grilleQPrev; yield return grilleThrottle;
            yield return ChainQ; yield return chainQPrev; yield return chainThrottle;
            yield return fanSigma;
            if(GasAmountRef!=null) yield return GasAmountRef;
        }

        private static bool ValidHistorySpeciesKey(string key)
        {
            if(string.IsNullOrWhiteSpace(key)) return false;
            try { return HistoryText.GetByteCount(key)<=256; }
            catch(EncoderFallbackException) { return false; }
        }

        private static void WriteHistorySpecies(BinaryWriter writer,Dictionary<string,double[]> fields)
        {
            HistoryNeed(fields.Count<=HistoryMaxSpecies,"species count");
            writer.Write(fields.Count);
            foreach(var pair in fields.OrderBy(p=>p.Key,StringComparer.Ordinal))
            {
                HistoryNeed(ValidHistorySpeciesKey(pair.Key),"species key");
                writer.Write(pair.Key);
                foreach(double value in pair.Value) writer.Write(value);
            }
        }

        // A loaded definition can reach graph storage after any later gas
        // step. Reserve the format's two row budgets before owning the map.
        internal void RequireBoundedCheckpointSpecies(IEnumerable<(string name, bool bridge)> available)
        {
            lock (GasLock)
            {
                var concentrations = new HashSet<string>(GasConc.Keys, StringComparer.Ordinal);
                var requests = new HashSet<string>(GasTakeCarry.Keys, StringComparer.Ordinal);
                foreach (var (name, bridge) in available)
                {
                    HistoryNeed(ValidHistorySpeciesKey(name) && name.IndexOfAny(new[]{'|', ':', '\r', '\n'}) < 0,
                        "unsaveable gas definition");
                    concentrations.Add(name);
                    if (bridge) requests.Add(name);
                }
                HistoryNeed(concentrations.Count <= HistoryMaxSpecies && requests.Count <= HistoryMaxSpecies,
                    "gas definitions exceed the species limit");
            }
        }

        internal string CaptureBoundedHistory(int mapId,int tick,bool settled,bool general=false)
        {
            lock(GasLock)
            {
                HistoryDomain(mapId,tick,settled,general:general);
                return EncodeBoundedHistory(mapId,tick,general);
            }
        }

        // The caller holds exclusive ownership of the live map and ledger. The
        // graph lock binds both payloads to the same settled transport state.
        internal (string Delivery,string History) PreviewBoundedCheckpoint(int mapId,int tick,bool settled,
            DuctDeliveries ledger,bool general=false)
        {
            lock(GasLock)
            {
                HistoryDomain(mapId,tick,settled,previewGives:true,general:general);
                HistoryNeed(ledger!=null && !BoundedReceiverReplaced && (!general || ledger.CanPreviewGeneral),"unsupported delivery owner");
                var ports=new HashSet<int>(Grilles.Select(g=>g.Port));
                HistoryNeed(ports.All(cell=>(uint)cell<(long)Width*Height) &&
                    ledger.PendingCells(mapId,Width,Height).All(row=>general
                        ? (uint)row.cell<(long)Width*Height && ValidHistorySpeciesKey(row.species)
                        : ports.Contains(row.cell) && GasConc.ContainsKey(row.species)),
                    "unmatched original delivery cell or species");
                foreach(var row in GasGiveCarry)
                {
                    HistoryNeed(ValidHistorySpeciesKey(row.Key) && row.Key.IndexOfAny(new[]{'|',':','\r','\n'})<0 &&
                        row.Value!=null && row.Value.Length==Grilles.Length &&
                        row.Value.All(v=>double.IsFinite(v) && v>=0) && (GasConc.ContainsKey(row.Key) || row.Value.All(v=>v==0)),
                        "invalid or unmatched graph give");
                }
                string delivery=ledger.PreviewCollection(mapId,this,settled);
                HistoryNeed(delivery!=null,"unsettled or invalid delivery preview");
                return (delivery,EncodeBoundedHistory(mapId,tick,general));
            }
        }

        private string EncodeBoundedHistory(int mapId,int tick,bool general)
        {
            ValidateBoundedMigrationState();
            var requests=CopyBoundedCarries(GasTakeCarry,1);
            using(var bytes=new MemoryStream())
            using(var w=new BinaryWriter(bytes,HistoryText,true))
            {
                w.Write(general?GeneralHistoryVersion:HistoryVersion); w.Write(mapId); w.Write(tick); w.Write(Width); w.Write(Height);
                w.Write(NodeCount);
                for(int i=0;i<NodeCount;i++) { w.Write(NodeCell[i]); w.Write(NodeLayer[i]); }
                if (general) { w.Write(Grilles.Length); w.Write(Fans.Length); }
                foreach(var g in Grilles)
                {
                    w.Write(g.Id); w.Write(g.Port); w.Write(g.Duct); w.Write(g.NormalX); w.Write(g.NormalZ);
                }
                foreach(var f in Fans)
                {
                    w.Write(f.Id); w.Write(f.Cell); w.Write(f.DirX); w.Write(f.DirZ);
                }
                w.Write(ChainCount);
                for(int i=0;i<ChainCount;i++)
                {
                    w.Write(ChainCellCount[i]);
                    for(int j=0;j<ChainCellCount[i];j++) w.Write(ChainCells[ChainCellStart[i]+j]);
                }
                w.Write(GasAmountRef!=null);
                foreach(var row in HistoryRows()) foreach(double v in row) w.Write(v);
                WriteHistorySpecies(w,GasConc);
                WriteHistorySpecies(w,requests);
                w.Flush();
                HistoryNeed(bytes.Length+32<=HistoryMaxBytes,"payload size");
                w.Write(SHA256.HashData(bytes.ToArray()));
                return Convert.ToBase64String(bytes.ToArray());
            }
        }

        private static void ReadHistorySpecies(BinaryReader reader,Dictionary<string,double[]> fields,int length)
        {
            int count=reader.ReadInt32();
            HistoryNeed(count>=0 && count<=HistoryMaxSpecies,"bad species count");
            for(int i=0;i<count;i++)
            {
                string key=reader.ReadString();
                HistoryNeed(ValidHistorySpeciesKey(key) && !fields.ContainsKey(key),"bad species identity");
                var values=new double[length];
                for(int j=0;j<length;j++) values[j]=reader.ReadDouble();
                fields.Add(key,values);
            }
        }

        // Reconstruct in the saved order only after matching every live
        // device and cell. Never patch an installed graph while decoding.
        internal DuctNetwork RestoreBoundedHistory(int mapId,int tick,bool settled,string payload,bool general=false)
        {
            HistoryDomain(mapId,tick,settled,general:general);
            HistoryNeed(GasTakeCarry.Count==0 && !string.IsNullOrEmpty(payload) &&
                payload.Length<=4*((HistoryMaxBytes+2)/3),"occupied receiver or invalid payload");
            try
            {
                byte[] data=Convert.FromBase64String(payload);
                int length=data.Length-32;
                HistoryNeed(length>0 && data.Length<=HistoryMaxBytes &&
                    SHA256.HashData(data.AsSpan(0,length)).AsSpan().SequenceEqual(data.AsSpan(length)),"checksum");
                using(var r=new BinaryReader(new MemoryStream(data,0,length,false),HistoryText))
                {
                    HistoryNeed(r.ReadInt32()==(general?GeneralHistoryVersion:HistoryVersion) && r.ReadInt32()==mapId && r.ReadInt32()==tick &&
                        r.ReadInt32()==Width && r.ReadInt32()==Height && r.ReadInt32()==NodeCount,"map, clock or size");
                    var cells=new int[NodeCount]; var layers=new byte[NodeCount];
                    var pending=new HashSet<int>(NodeCell);
                    for(int i=0;i<cells.Length;i++)
                    {
                        cells[i]=r.ReadInt32(); layers[i]=r.ReadByte();
                        int node=NodeOf(cells[i],false);
                        HistoryNeed(node>=0 && pending.Remove(cells[i]) && NodeLayer[node]==layers[i],"changed cell or layer");
                    }
                    if (general)
                        HistoryNeed(r.ReadInt32()==Grilles.Length && r.ReadInt32()==Fans.Length,"changed device count");
                    var specs=new GrilleSpec[Grilles.Length];
                    var live=Grilles.ToDictionary(g=>g.Id);
                    for(int i=0;i<specs.Length;i++)
                    {
                        int id=r.ReadInt32();
                        HistoryNeed(live.TryGetValue(id,out var g) && live.Remove(id) &&
                            r.ReadInt32()==g.Port && r.ReadInt32()==g.Duct &&
                            r.ReadInt32()==g.NormalX && r.ReadInt32()==g.NormalZ,"changed grille");
                        specs[i]=g;
                    }
                    var fanSpecs=new FanSpec[Fans.Length];
                    var liveFans=Fans.ToDictionary(f=>f.Id);
                    for(int i=0;i<fanSpecs.Length;i++)
                    {
                        int id=r.ReadInt32();
                        HistoryNeed(liveFans.TryGetValue(id,out var fan) && liveFans.Remove(id) &&
                            r.ReadInt32()==fan.Cell && r.ReadInt32()==fan.DirX && r.ReadInt32()==fan.DirZ,"changed fan");
                        fanSpecs[i]=fan;
                    }
                    var next=new DuctNetwork(Width,Height,cells,specs,fanSpecs,layers);
                    HistoryNeed(r.ReadInt32()==next.ChainCount,"changed chain count");
                    for(int i=0;i<next.ChainCount;i++)
                    {
                        HistoryNeed(r.ReadInt32()==next.ChainCellCount[i],"changed chain length");
                        for(int j=0;j<next.ChainCellCount[i];j++)
                            HistoryNeed(r.ReadInt32()==next.ChainCells[next.ChainCellStart[i]+j],"changed directed path");
                    }
                    if(r.ReadBoolean()) next.GasAmountRef=new double[NodeCount];
                    foreach(var row in next.HistoryRows())
                        for(int i=0;i<row.Length;i++) row[i]=r.ReadDouble();
                    ReadHistorySpecies(r,next.GasConc,NodeCount);
                    ReadHistorySpecies(r,next.GasTakeCarry,Grilles.Length);
                    HistoryNeed(r.BaseStream.Position==length && next.CaptureBoundedHistory(mapId,tick,true,general)==payload,
                        "noncanonical history");
                    if (general || next.ComponentCount > 1) next.RetainDetachedPipes(general);
                    return next;
                }
            }
            catch(Exception e) when(e is IOException || e is FormatException || e is ArgumentException)
            {
                throw new InvalidOperationException("Malformed duct checkpoint",e);
            }
        }
    }
}
#endif
