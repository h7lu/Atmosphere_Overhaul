#if RW17
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AtmosphereOverhaul.Simulation
{
    // One coordinator per map. Collect only after all transport on the old graph.
    // Capture, payment and graph publication are mutually exclusive owner operations.
    internal sealed class DuctDeliveries
    {
        readonly int map, width, height;
        Dictionary<(int cell,string species),double> owed=new Dictionary<(int,string),double>();
        bool paying, failed, generalOwner;
        // Only the map that collected the old graph can publish its replacement.
        // Keep a receipt, without retaining a detached graph for the life of a map.
        WeakReference<DuctNetwork> collected;
        DuctNetwork replacement;

        internal DuctDeliveries(int map,int width,int height)
        {
            if(width<=0 || height<=0 || (long)width*height>int.MaxValue)
                throw new ArgumentOutOfRangeException();
            this.map=map; this.width=width; this.height=height;
        }

        internal double Due(int cell,string species) =>
            owed.TryGetValue((cell,species),out var amount) ? amount : 0;

        internal (int cell,string species)[] PendingCells(int owner,int width,int height)
        {
            if(failed || paying || owner!=map || width!=this.width || height!=this.height)
                throw new InvalidOperationException("Unsettled or mismatched delivery owner.");
            return owed.Keys.ToArray();
        }

        bool Valid(int cell,string species,double amount) =>
            (uint)cell<(uint)(width*height) && !string.IsNullOrWhiteSpace(species) &&
            species.IndexOfAny(new[]{'|',':','\r','\n'})<0 && double.IsFinite(amount) && amount>0;

        // A failed preflight leaves BOTH stores unchanged. After commit the graph
        // can be retired even if the last grille or the entire network disappeared.
        internal bool Collect(int owner,DuctNetwork graph,bool settled)
        {
            if(generalOwner || !TryStageCollection(owner,graph,settled,out var next)) return false;
            var receipt=new WeakReference<DuctNetwork>(graph);
            owed=next;
            graph.GasGiveCarry.Clear();
            collected=receipt;
            return true;
        }

        // Observe a settled boundary without moving balances off a continuing graph
        // or issuing an ownership receipt. The caller holds the same exclusive cut.
        internal string PreviewCollection(int owner,DuctNetwork graph,bool settled) =>
            TryStageCollection(owner,graph,settled,out var next) ? FormatBalances(next) : null;

        private bool TryStageCollection(int owner,DuctNetwork graph,bool settled,
            out Dictionary<(int cell,string species),double> next)
        {
            next=null;
            if(failed || paying || !settled || map!=owner || graph==null || !graph.BoundedOwnsTransport || graph.Width!=width || graph.Height!=height ||
                graph.Prepared || graph.PendingGas.Count!=0) return false;
            if(replacement!=null && graph!=replacement) return false;
            next=new Dictionary<(int,string),double>(owed);
            foreach(var pair in graph.GasGiveCarry)
            {
                if(pair.Value.Length!=graph.Grilles.Length) return false;
                for(int i=0;i<pair.Value.Length;i++)
                {
                    double add=pair.Value[i];
                    if(add==0) continue;
                    var key=(graph.Grilles[i].Port,pair.Key);
                    if(!Valid(key.Item1,key.Item2,add)) return false;
                    next.TryGetValue(key,out double prior);
                    double total=prior+add;
                    if(!double.IsFinite(total) || total==prior || (prior>0 && total==add)) return false;
                    next[key]=total;
                }
            }
            return true;
        }

        // Under the same exclusive map edit as the final registry check and
        // no-throw graph swap. Old balances stay at their original cells.
        internal void AcceptReceiverReplacement(int owner,DuctNetwork current,DuctNetwork next,bool settled)
        {
            if(generalOwner || failed || paying || !settled || owner!=map || current==null || next==null ||
                collected==null || !collected.TryGetTarget(out var source) || source!=current ||
                !next.BoundedReceiverReplaced || current.GasGiveCarry.Count!=0)
                throw new InvalidOperationException("Missing settled receiver handoff.");
            next.AcceptBoundedMigrationFrom(current,true);
            replacement=next;
            collected=null;
        }

        // General device edit: stage the complete old give balance by original
        // cell before accepting the detached successor. Do not call Collect
        // separately: a failed successor check must leave both owners intact.
        internal void AcceptGeneralDeviceEdit(int owner,DuctNetwork current,DuctNetwork next,bool settled,bool previewOnly=false)
        {
            if(next==null || replacement!=null || collected!=null || !TryStageCollection(owner,current,settled,out var balances))
                throw new InvalidOperationException("Unsettled general device delivery handoff.");
            next.AcceptGeneralDeviceMigrationFrom(current,settled,previewOnly);
            if(previewOnly) return;
            owed=balances;
            generalOwner=true;
            // A general ledger owns cells, not one successor graph. The map
            // authenticates the current graph at each settled payment boundary.
            // A subsequent device-stable pipe migration must not strand debt.
            collected=null;
        }

        internal bool CanServiceAlongside(DuctNetwork graph) =>
            !generalOwner && graph!=null && graph==replacement && graph.BoundedOwnsTransport && graph.BoundedReceiverReplaced;

        // What a handoff to Legacy leaves behind, for its log line.
        internal string OwedSummary()
        {
            if(owed.Count==0) return "none";
            return owed.Count+" cell/species, total "+owed.Values.Sum().ToString("G6",CultureInfo.InvariantCulture)+
                ", max "+owed.Values.Max().ToString("G6",CultureInfo.InvariantCulture);
        }

        internal bool CanPreviewGeneral => !failed && !paying && replacement==null && collected==null;

        // Caller has exclusive ownership of the map and its current graph.
        // General map debt may coexist with new graph-owned gives, including
        // a new device installed on an old receiver cell. Original cell and
        // species identity, not the current device identity, owns accepted gas.
        internal bool CanServiceGeneral(int owner,DuctNetwork graph) =>
            generalOwner && CanPreviewGeneral && owner==map && graph!=null &&
            graph.Width==width && graph.Height==height && graph.BoundedOwnsTransport &&
            !graph.BoundedReceiverReplaced && !graph.Prepared && graph.PendingGas.Count==0;

        // At a paid graph boundary, combine only coincident residuals with
        // existing map debt. The stock checkpoint already sums these same
        // original-cell balances. This avoids stranding two sub-unit bridge
        // residues separately until reload, without a new save representation.
        // Unrelated graph gives remain graph-owned. No actual gas is written here.
        internal void CoalesceGeneralGives(int owner, DuctNetwork graph)
        {
            if(!CanServiceGeneral(owner,graph))
                throw new InvalidOperationException("Unsettled general delivery coalescence.");
            if(owed.Count==0 || graph.GasGiveCarry.Count==0) return;
            Dictionary<(int cell,string species),double> combined=null;
            List<(double[] row,int index)> moved=null;
            foreach(var pair in graph.GasGiveCarry)
            {
                if(pair.Value==null || pair.Value.Length!=graph.Grilles.Length)
                    throw new InvalidOperationException("Invalid general give row.");
                for(int i=0;i<pair.Value.Length;i++)
                {
                    double add=pair.Value[i];
                    var key=(graph.Grilles[i].Port,pair.Key);
                    if(add==0 || !owed.TryGetValue(key,out double prior)) continue;
                    if(!Valid(key.Item1,key.Item2,add))
                        throw new InvalidOperationException("Invalid coincident general give.");
                    double total=prior+add;
                    if(!double.IsFinite(total) || total==prior || total==add)
                        throw new InvalidOperationException("Unrepresentable coincident general give.");
                    if(combined==null)
                    {
                        combined=new Dictionary<(int,string),double>(owed);
                        moved=new List<(double[],int)>();
                    }
                    if(combined[key]!=prior)
                        throw new InvalidOperationException("Duplicate general give identity.");
                    combined[key]=total;
                    moved.Add((pair.Value,i));
                }
            }
            if(combined==null) return;
            // All entries have been staged before either owner changes.
            owed=combined;
            foreach(var item in moved) item.row[item.index]=0d;
        }

        // AOE4/V2 joins the complete original-cell ledger to a fresh graph.
        // Keep balances on the map even if the original grille was removed.
        // Revalidate the same canonical checkpoint before granting authority.
        internal bool KeepGeneralDebt(int owner,DuctNetwork graph,bool settled,string history,int tick)
        {
            if(!CanPreviewGeneral || !settled || owner!=map || graph==null ||
                graph.Width!=width || graph.Height!=height || !graph.BoundedOwnsTransport ||
                graph.Prepared || graph.PendingGas.Count!=0 || graph.GasGiveCarry.Count!=0 ||
                string.IsNullOrEmpty(history)) return false;
            try
            {
                if(graph.PreviewBoundedCheckpoint(owner,tick,true,this,true)!=(Capture(),history)) return false;
            }
            catch(Exception error) when(error is InvalidOperationException || error is ArgumentException)
            { return false; }
            generalOwner=true;
            return true;
        }

        // The map must hold exclusive ownership of this settled, restored graph.
        // The verified saved history binds the original hardware and port order.
        internal bool ReturnToSurvivors(int owner,DuctNetwork graph,bool settled,string history,int tick,bool general=false)
        {
            if(generalOwner || failed || paying || replacement!=null || !settled || owner!=map || graph==null || graph.BoundedReceiverReplaced || !graph.BoundedOwnsTransport || graph.Width!=width || graph.Height!=height ||
                string.IsNullOrEmpty(history)) return false;
            lock(graph.GasLock)
            {
                if(graph.Prepared || graph.PendingGas.Count!=0 || graph.GasGiveCarry.Count!=0) return false;
                try
                {
                    if(graph.CaptureBoundedHistory(owner,tick,settled,general)!=history) return false;
                }
                catch(Exception error) when(error is InvalidOperationException || error is ArgumentException)
                {
                    return false;
                }
                if(owed.Count==0) return true;

                var ports=new Dictionary<int,int>(graph.Grilles.Length);
                for(int i=0;i<graph.Grilles.Length;i++)
                    if(!ports.TryAdd(graph.Grilles[i].Port,i)) return false;

                var staged=new Dictionary<string,double[]>(StringComparer.Ordinal);
                foreach(var entry in owed)
                {
                    var key=entry.Key;
                    if(!Valid(key.cell,key.species,entry.Value) || !ports.TryGetValue(key.cell,out int index) ||
                        !graph.GasConc.ContainsKey(key.species)) return false;
                    if(!staged.TryGetValue(key.species,out var amounts))
                    {
                        amounts=new double[graph.Grilles.Length];
                        staged.Add(key.species,amounts);
                    }
                    amounts[index]=entry.Value;
                }

                graph.GasGiveCarry.EnsureCapacity(staged.Count);
                foreach(var entry in staged) graph.GasGiveCarry.Add(entry.Key,entry.Value);
                collected=null;
                owed.Clear();
                return true;
            }
        }

        // Graph and map owners share the same representability rule.
        internal static float PaymentTarget(double amount,float before,bool bridge,float cap)
        {
            if(!float.IsFinite(cap)) return before;
            if(bridge) cap=Math.Min(cap,255);
            if(!double.IsFinite(amount) || amount<=0 ||
                !float.IsFinite(before) || before<0 || before>=cap ||
                (bridge && before!=Math.Floor(before))) return before;
            double offer=Math.Min(amount,(double)cap-before);
            if(bridge) offer=Math.Floor(offer);
            float target=(float)(before+offer);
            if((double)target-before>offer) target=MathF.BitDecrement(target);
            // ManagedScalar save filters densities through 0.001 inclusive.
            if(target<=before || (!bridge && target<=.001f) ||
                amount-((double)target-before)==amount) return before;
            return target;
        }

        // Use a stable view of the destination and verify the actual write. Do not
        // round a fractional bridge delivery up, or debit an invisible float delta.
        internal double Pay(int owner,int cell,string species,bool open,bool bridge,float cap,
            Func<float> read,Action<float> write)
        {
            if(failed || paying || owner!=map || !open || !float.IsFinite(cap) || cap<=0) return 0;
            double amount=Due(cell,species);
            if(amount==0) return 0;
            paying=true;
            try
            {
                float before=read();
                float target=PaymentTarget(amount,before,bridge,cap);
                if(!(target>before)) return 0;
                double remaining=amount-((double)target-before);
                write(target);
                float after=read();
                if(after!=target) throw new InvalidOperationException("gas write mismatch");
                if(remaining==0) owed.Remove((cell,species));
                else owed[(cell,species)]=remaining;
                return (double)after-before;
            }
            catch { failed=true; throw; }
            finally { paying=false; }
        }

        internal string Capture()
        {
            if(paying || failed) throw new InvalidOperationException("unsettled delivery");
            return FormatBalances(owed);
        }

        private string FormatBalances(Dictionary<(int cell,string species),double> balances)
        {
            var rows=new List<string> { FormattableString.Invariant($"1:{map}:{width}:{height}:{balances.Count}") };
            foreach(var row in balances.OrderBy(p=>p.Key.cell).ThenBy(p=>p.Key.species,StringComparer.Ordinal))
                rows.Add(FormattableString.Invariant($"{row.Key.cell}:{row.Key.species}:{row.Value:R}"));
            return string.Join("|",rows);
        }

        // Decode into a fresh map before exposing it. Missing tag is pre-extension.
        internal static DuctDeliveries Restore(int map,int width,int height,string payload)
        {
            var next=new DuctDeliveries(map,width,height);
            if(payload==null) return next;
            var rows=payload.Split('|');
            if(rows[0]!=FormattableString.Invariant($"1:{map}:{width}:{height}:{rows.Length-1}"))
                throw new FormatException("delivery header");
            for(int i=1;i<rows.Length;i++)
            {
                var fields=rows[i].Split(':');
                if(fields.Length!=3 ||
                    !int.TryParse(fields[0],NumberStyles.None,CultureInfo.InvariantCulture,out int cell) ||
                    !double.TryParse(fields[2],NumberStyles.Float,CultureInfo.InvariantCulture,out double amount) ||
                    !next.Valid(cell,fields[1],amount) || !next.owed.TryAdd((cell,fields[1]),amount))
                    throw new FormatException("delivery row");
            }
            return next;
        }
    }
}
#endif
