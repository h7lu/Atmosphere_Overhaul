using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    // Offline only. No new public setter on the real network.
    static double[] Spins(DuctNetwork net) => (double[])typeof(DuctNetwork)
        .GetField("fanSigma",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(net);

    static double[][] Fields(DuctNetwork n) => new[]{n.NodeT,n.NodeVapor,n.NodeMist,n.NodeOxygen,
        n.NodePressureAbs,n.NodeAmount};

    // A shared ID with changed geometry requires live identity resolution.
    static bool MapIds<T>(T[] old,T[] next,Func<T,int> id,out int[] prior) where T:struct
    {
        var lookup=new Dictionary<int,int>();
        for(int i=0;i<old.Length;i++) if(!lookup.TryAdd(id(old[i]),i)) { prior=null; return false; }
        prior=new int[next.Length];
        var seen=new HashSet<int>();
        for(int i=0;i<next.Length;i++)
        {
            if(!seen.Add(id(next[i]))) return false;
            if(!lookup.TryGetValue(id(next[i]),out prior[i])) prior[i]=-1;
            else if(!old[prior[i]].Equals(next[i])) return false;
        }
        return true;
    }

    static bool Balances(Dictionary<string,double[]> old,Dictionary<string,double[]> next,
        int oldCount,int[] prior)
    {
        var kept=new HashSet<int>(prior);
        foreach(var pair in old)
        {
            if(pair.Value.Length!=oldCount) return false;
            for(int i=0;i<oldCount;i++)
                if(!double.IsFinite(pair.Value[i]) || pair.Value[i]<0 || (pair.Value[i]!=0 && !kept.Contains(i))) return false;
            next.Add(pair.Key,prior.Select(i=>i<0 ? 0 : pair.Value[i]).ToArray());
        }
        return true;
    }

    static bool ValidState(DuctNetwork graph)
    {
        return Fields(graph).All(v=>v.All(double.IsFinite)) &&
            graph.NodeAmount.All(v=>v>0) && graph.NodePressureAbs.All(v=>v>0) &&
            graph.GasConc.Values.All(v=>v.All(x=>double.IsFinite(x) && x>=0)) &&
            (graph.GasAmountRef==null || graph.GasAmountRef.All(x=>double.IsFinite(x) && x>0)) &&
            graph.GrilleQ.All(double.IsFinite) && graph.SkyQ.All(double.IsFinite) &&
            graph.ChainQ.All(double.IsFinite) && Spins(graph).All(double.IsFinite);
    }

    // Exclusive collection, map epoch and live object checks are caller preconditions.
    // Reset indices refer to the previous and next immutable snapshots respectively.
    bool Migrate(ref DuctNetwork owner,DuctNetwork spec,bool collected,
        out (int[] removed,int[] added) reset)
    {
        reset=default;
        var old=owner;
        if(!collected || old.Prepared || old.PendingGas.Count!=0 || !ValidState(old) ||
            old.Width!=spec.Width || old.Height!=spec.Height ||
            !MapIds(old.Grilles,spec.Grilles,g=>g.Id,out var grilles) ||
            !MapIds(old.Fans,spec.Fans,f=>f.Id,out var fans) ||
            !MapIds(old.Skies,spec.Skies,k=>k.Id,out var skies)) return false;

        var next=new DuctNetwork(spec.Width,spec.Height,spec.NodeCell,spec.Grilles,spec.Fans,
            spec.NodeLayer,spec.Skies);
        if(!SameLayout(spec,next) ||
            !Balances(old.GasTakeCarry,next.GasTakeCarry,old.Grilles.Length,grilles) ||
            !Balances(old.GasGiveCarry,next.GasGiveCarry,old.Grilles.Length,grilles)) return false;

        // An empty predecessor forces actual Legacy initialization, even when another
        // layer occupies the same cell. No live save data or float round trip.
        var empty=new DuctNetwork(old.Width,old.Height,new int[0],new DuctNetwork.GrilleSpec[0],
            new DuctNetwork.FanSpec[0]);
        TransferDuctState(empty,next);
        var prior=new int[next.NodeCount];
        var retained=new HashSet<int>();
        var source=Fields(old);
        var dest=Fields(next);
        if(old.GasAmountRef!=null)
        {
            if(old.GasAmountRef.Length!=old.NodeCount) return false;
            next.GasAmountRef=(double[])next.NodeAmount.Clone();
        }
        foreach(var gas in old.GasConc)
        {
            if(gas.Value.Length!=old.NodeCount) return false;
            next.GasConc.Add(gas.Key,new double[next.NodeCount]);
        }
        for(int n=0;n<next.NodeCount;n++)
        {
            byte layer=next.NodeLayer[n];
            int p=old.NodeOf(next.NodeCell[n],DuctNetwork.IsHiddenLayer(layer));
            prior[n]=p>=0 && old.NodeLayer[p]==layer ? p : -1;
            if(prior[n]<0) continue;
            if(!retained.Add(p)) return false;
            for(int k=0;k<source.Length;k++) dest[k][n]=source[k][p];
            if(old.GasAmountRef!=null) next.GasAmountRef[n]=old.GasAmountRef[p];
            foreach(var gas in old.GasConc) next.GasConc[gas.Key][n]=gas.Value[p];
        }
        for(int g=0;g<grilles.Length;g++) if(grilles[g]>=0) next.GrilleQ[g]=old.GrilleQ[grilles[g]];
        for(int k=0;k<skies.Length;k++) if(skies[k]>=0) next.SkyQ[k]=old.SkyQ[skies[k]];
        var spin=Spins(next);
        var matched=new int[next.ChainCount];
        for(int f=0;f<fans.Length;f++)
        {
            if(fans[f]<0) continue;
            spin[f]=old.FanSpin(fans[f]);
            int c=next.FanChain[f], previous=old.FanChain[fans[f]];
            if(c<0 || previous<0 || ++matched[c]!=next.ChainFanCount[c]) continue;
            // Only an identical oriented path with all fan identities retained owns Q.
            if(next.ChainCellCount[c]!=old.ChainCellCount[previous]) continue;
            if(Enumerable.Range(0,next.ChainCellCount[c]).All(j=>
                prior[next.ChainCells[next.ChainCellStart[c]+j]]==
                old.ChainCells[old.ChainCellStart[previous]+j])) next.ChainQ[c]=old.ChainQ[previous];
        }
        if(!ValidState(next)) return false;
        reset=(Enumerable.Range(0,old.NodeCount).Where(i=>!retained.Contains(i)).ToArray(),
            Enumerable.Range(0,next.NodeCount).Where(i=>prior[i]<0).ToArray());
        owner=next;
        return true;
    }

    void CheckMigration(DuctNetwork a)
    {
        var live=a;
        a.NodeMist[0]=.123456789123;
        a.GasAmountRef[0]=.375;
        // Binary-exact sums while still detecting a float round trip.
        a.GasConc["trace2"]=Enumerable.Repeat(.125+1d/(1L<<35),a.NodeCount).ToArray();
        a.GasGiveCarry["trace2"]=new[]{0d,0,0,.75};
        var original=Fields(a).Select(v=>(double[])v.Clone()).ToArray();
        void CheckSpecies(DuctNetwork before,int[] removed,int[] added)
        {
            foreach(string gas in before.GasConc.Keys)
            {
                double Sum(DuctNetwork graph,IEnumerable<int> nodes) =>
                    nodes.Sum(i=>graph.GasAmountRef[i]*graph.GasConc[gas][i]);
                Need(Sum(before,Enumerable.Range(0,before.NodeCount))-Sum(before,removed)+Sum(live,added)
                    ==Sum(live,Enumerable.Range(0,live.NodeCount)),"gas reference balance "+gas);
            }
        }
        void Reject(DuctNetwork spec,string label,bool collected=true)
        {
            Need(!Migrate(ref live,spec,collected,out var reset) && live==a &&
                reset.removed==null && reset.added==null && Inventory(a)==14 &&
                Fields(a).Select((v,i)=>v.SequenceEqual(original[i])).All(ok=>ok) &&
                a.GasGiveCarry["trace2"][3]==.75 && a.GasTakeCarry["tracer"][0]==.25 &&
                a.FanSpin(0)>0,label);
        }
        Reject(Line(),"uncollected",false);
        a.GasGiveCarry["trace2"][1]=double.NaN;
        Reject(Line(),"nonfinite carry");
        a.GasGiveCarry["trace2"][1]=0;
        a.GasConc["trace2"][1]=-1;
        Reject(Line(),"negative sample");
        a.GasConc["trace2"][1]=a.GasConc["trace2"][0];
        a.Prepared=true;
        Reject(Line(),"unfinished");
        a.Prepared=false;
        var pending=new DuctGasStep();
        a.PendingGas.Add(pending);
        Reject(Line(),"undrained");
        Need(a.PendingGas.Single()==pending,"queue preserved");
        a.PendingGas.Clear();
        foreach(int g in new[]{0,1,3})
        {
            var replacement=Line();
            replacement.Grilles[g].Id+=100;
            Reject(replacement,"orphan balance");
        }
        var invalid=Line();
        invalid.Grilles[2].Id=invalid.Grilles[1].Id;
        Reject(invalid,"duplicate grille ID");
        invalid=Line();
        invalid.Fans[0].DirX=-1;
        Reject(invalid,"reused fan ID");
        var split=Line(split:true,reverse:true);
        Need(Migrate(ref live,split,true,out var edit) && edit.removed.Single()==a.NodeOf(25)
            && edit.added.Length==0 && live.ComponentCount==2,"split accounting");
        CheckSpecies(a,edit.removed,edit.added);
        Need(Inventory(live)==Inventory(a)-a.NodeAmount[edit.removed[0]]*a.GasConc["tracer"][edit.removed[0]],
            "removed tracer");
        Need(live.GasTakeCarry["tracer"][3]==.25 && live.GasGiveCarry["tracer"][2]==.5 &&
            live.GasGiveCarry["trace2"][0]==.75 && live.FanSpin(0)==a.FanSpin(0) &&
            live.ChainQ.SequenceEqual(a.ChainQ) && live.GrilleQ.SequenceEqual(a.GrilleQ.Reverse()),"split owners");
        var disconnected=live;
        engine.Temperature.Read[25]=float.NaN;
        Need(!Migrate(ref live,Line(),true,out edit) && live==disconnected &&
            edit.added==null && edit.removed==null,"nonfinite new cell, no publication");
        engine.Temperature.Read[25]=17;
        Need(Migrate(ref live,Line(),true,out edit) && edit.added.Single()==live.NodeOf(25)
            && edit.removed.Length==0 && live.ComponentCount==1 && Inventory(live)==13 &&
            live.NodeT[edit.added[0]]==17 && live.GasAmountRef[edit.added[0]]==DuctNetwork.NodeVolume &&
            live.GasConc.Values.All(v=>v[edit.added[0]]==0),
            "rejoin initialization");
        CheckSpecies(disconnected,edit.removed,edit.added);
        foreach(int i in Enumerable.Range(0,a.NodeCount).Except(edit.added))
            Need(Fields(live).Select((v,k)=>v[i]==original[k][i]).All(ok=>ok) &&
                live.GasAmountRef[i]==a.GasAmountRef[i] && live.GasConc["trace2"][i]==a.GasConc["trace2"][i],
                "exact survivor");
        var fresh=Line();
        fresh.Grilles[2].Id+=100;
        fresh.Fans[0].Id+=100;
        Need(Migrate(ref live,fresh,true,out edit) && live.GrilleQ[2]==0 && live.ChainQ.Single()==0 &&
            live.FanSpin(0)==0 && live.GasGiveCarry["trace2"][3]==.75,"replacement");
        live.GasGiveCarry["trace2"][3]=0;
        Need(a.GasGiveCarry["trace2"][3]==.75,"detached balances");
        Console.WriteLine("Migration: split -1 tracer, rejoin +0. Exact survivors, replacement and refusal checks passed.");
    }
}
