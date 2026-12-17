using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    // Stand in only for the map size and ambient sample used to fill new cells.
    sealed class Field { internal float[] Read = new float[55]; }
    // Instance fixture for the linked legacy donor sampler. The separate
    // Simulation.LocalAtmosphereEngine static pressure stub stays unchanged.
    sealed class LocalAtmosphereEngine
    {
        internal int Size => 55;
        internal int Width => 11;
        internal int Height => 5;
        internal float[] ObstacleMask = Enumerable.Repeat(1f,55).ToArray();
        internal Field Temperature = new Field(), Moisture = new Field(), Oxygen = new Field();
    }
    readonly LocalAtmosphereEngine engine = new LocalAtmosphereEngine();
    readonly (int x,int z) size = (11,5);
    BoundaryTransfer map => this;
    (int x,int z) Size => size;
    List<DuctCellSave> ductSaved;
    Dictionary<int,float> ductGrilleFlowSaved;

    static void Need(bool valid,string label)
    {
        if (!valid) throw new InvalidOperationException(label);
    }

    static DuctNetwork Line(bool split=false,bool reverse=false)
    {
        var cells = Enumerable.Range(24,7).Where(c=>!split || c!=25).ToArray();
        var ports = new[]{24,26,28,30};
        if (reverse) { Array.Reverse(cells); Array.Reverse(ports); }
        return new DuctNetwork(11,5,cells,
            ports.Select(c=>new DuctNetwork.GrilleSpec{Port=c,Duct=c,Floor=true,Id=c}).ToArray(),
            new[]{new DuctNetwork.FanSpec{Cell=27,DirX=1,Id=27}});
    }

    static double Inventory(DuctNetwork n)
    {
        return n.GasConc["tracer"].Zip(n.NodeAmount,(c,v)=>c*v).Sum();
    }

    // After collection, avoid migration entirely for identical ordered specs.
    // The caller must independently validate live object identity and map epoch.
    static bool SameLayout(DuctNetwork a,DuctNetwork b)
    {
        return a.Width==b.Width && a.Height==b.Height &&
            a.NodeCell.SequenceEqual(b.NodeCell) && a.NodeLayer.SequenceEqual(b.NodeLayer) &&
            a.Grilles.SequenceEqual(b.Grilles) && a.Fans.SequenceEqual(b.Fans) &&
            a.Skies.SequenceEqual(b.Skies);
    }

    void CheckLine()
    {
        var a=Line();
        a.FanSpeed[0]=1;
        a.GrilleRoomResistance=new double[4];
        var zero=new float[55];
        a.PrepareStep(zero,100000,Enumerable.Repeat(20f,55).ToArray(),zero,zero,
            engine.ObstacleMask,.4f,6,0.1);
        var flows=new double[4];
        a.EvaluateFlows(zero,flows,null);
        a.Record(flows,new double[4]);
        Need(a.Prepared && a.Recorded,"prepared control");
        a.FinishStep(100000);
        Need(a.FanSpin(0)>0,"fan control");
        // Exactly representable concentrations isolate transfer semantics from float rounding.
        a.GasConc["tracer"]=a.NodeCell.Select(cell=>(double)cell-23).ToArray();
        a.GasAmountRef=(double[])a.NodeAmount.Clone();
        a.GasTakeCarry["tracer"]=new[]{.25,0,0,0};
        a.GasGiveCarry["tracer"]=new[]{0,.5,0,0};
        for(int i=0;i<a.NodeCount;i++) a.NodeT[i]=a.NodeCell[i]+.125;
        for(int i=0;i<4;i++) a.GrilleQ[i]=i+.25;
        for(int i=0;i<a.ChainCount;i++) a.ChainQ[i]=i+.5;
        var unchanged=Line();
        var retained=SameLayout(a,unchanged) ? a : unchanged;
        Need(retained.FanSpin(0)>0 && retained.GasTakeCarry["tracer"][0]==.25 &&
            retained.GasGiveCarry["tracer"][1]==.5 && retained.GasAmountRef!=null,"reuse owner");
        var b=Line(reverse:true);
        Need(!SameLayout(a,b),"ordered component mapping changed");
        TransferDuctState(a,b);
        Need(b.ComponentCount==1 && Inventory(a)==Inventory(b),"reordered inventory");
        for(int i=0;i<b.NodeCount;i++)
            Need(b.NodeT[i]==a.NodeT[a.NodeOf(b.NodeCell[i])] &&
                b.GasConc["tracer"][i]==a.GasConc["tracer"][a.NodeOf(b.NodeCell[i])],"cell key");
        for(int i=0;i<4;i++) Need(b.GrilleQ[i]==a.GrilleQ[3-i],"grille ID");
        var before=new Dictionary<long,float>();
        var after=new Dictionary<long,float>();
        CaptureDuctFlows(a,before);
        CaptureDuctFlows(b,after);
        // Only the oriented edges emitted by CaptureDuctFlows are covered here.
        Need(before.Count==2 && before.Count==after.Count &&
            before.All(pair=>after[pair.Key]==pair.Value),"oriented chain flow");
        Need(b.FanSpin(0)==0 && b.GasTakeCarry.Count==0 &&
            b.GasGiveCarry.Count==0 && b.GasAmountRef==null,"Legacy reset witness");

        // A new grille at the same location must not inherit its predecessor's flow.
        var replaced=Line();
        replaced.Grilles[0].Id+=100;
        Need(!SameLayout(a,replaced),"component replacement");
        TransferDuctState(a,replaced);
        Need(replaced.GrilleQ[0]==0 && replaced.GrilleQ[1]==a.GrilleQ[1],"replaced grille");

        var c=Line(split:true);
        Need(!SameLayout(a,c),"changed volume");
        TransferDuctState(b,c);
        double removed=b.GasConc["tracer"][b.NodeOf(25)]*DuctNetwork.NodeVolume;
        Need(c.ComponentCount==2 && removed>0 && Inventory(c)==Inventory(b)-removed,"removed inventory");
        // A staged wall edit must sample the prospective geometry, without
        // changing the live engine used by the historical transfer.
        var prospective=new LocalAtmosphereEngine();
        prospective.ObstacleMask[25]=0f;
        Need(OpenSampleCell(25)==25 && OpenSampleCell(25,prospective)==26 &&
            engine.ObstacleMask[25]==1f,"prospective donor without live mask mutation");
        Console.WriteLine("PASS prospective donor geometry and unchanged live mask");
        engine.Temperature.Read[25]=17;
        var d=Line();
        TransferDuctState(c,d);
        Need(d.ComponentCount==1 && d.NodeT[d.NodeOf(25)]==17 && d.GasConc["tracer"][d.NodeOf(25)]==0
            && Inventory(d)==Inventory(c),"new cell initialization");
        Console.WriteLine($"tracer {Inventory(a)} reordered {Inventory(b)} split {Inventory(c)} rejoined {Inventory(d)}");
        Console.WriteLine($"fan {a.FanSpin(0):R} -> {b.FanSpin(0)}. Take/give carries and amount reference reset.");
        CheckSave(a);
        CheckMigration(a);
    }

    void CheckLayers()
    {
        // Two separate layers can share a map cell. TransferDuctState keys only by cell.
        DuctNetwork Both() => new DuctNetwork(11,5,new[]{24,24},new DuctNetwork.GrilleSpec[0],
            new DuctNetwork.FanSpec[0],new[]{DuctNetwork.LayerCommon,DuctNetwork.LayerHidden});
        var a=Both();
        var b=Both();
        Need(a.NodeCount==2 && a.NodeOf(24,false)!=a.NodeOf(24,true),"layer control");
        a.GasConc["tracer"]=new[]{2d,6d};
        Need(SameLayout(a,b),"reuse two layers without transfer");
        // Detached remap for changed ordering. Require the full layer tag too.
        var reverse=new DuctNetwork(11,5,new[]{24,24},new DuctNetwork.GrilleSpec[0],
            new DuctNetwork.FanSpec[0],new[]{DuctNetwork.LayerHidden,DuctNetwork.LayerCommon});
        Need(!SameLayout(a,reverse),"changed layer ordering");
        var migrated=a;
        Need(Migrate(ref migrated,reverse,true,out var reset) && reset.removed.Length==0 &&
            reset.added.Length==0,"layer identity");
        Need(Inventory(migrated)==4 && migrated.GasConc["tracer"].SequenceEqual(new[]{6d,2d}),
            "layer-aware tracer remap");
        var device=new DuctNetwork(11,5,new[]{24,24},new DuctNetwork.GrilleSpec[0],
            new DuctNetwork.FanSpec[0],new[]{DuctNetwork.LayerDevice,DuctNetwork.LayerHidden});
        Need(Migrate(ref migrated,device,true,out reset) && reset.removed.Single()==1 &&
            reset.added.Single()==0 && migrated.GasConc["tracer"].SequenceEqual(new[]{0d,6d}),
            "new device volume at existing cell");
        TransferDuctState(a,b);
        Need(b.GasConc["tracer"].SequenceEqual(new[]{6d,6d}),"layer collision witness");
        Console.WriteLine($"two-layer tracer {Inventory(a)} -> {Inventory(b)}");
    }

    static void Main()
    {
        var check=new BoundaryTransfer();
        check.CheckLine();
        check.CheckLayers();
        check.CheckBoundedHistory();
        CheckBoundedQueue();
        SplitCases.Run();
        new Mask().Run();
    }
}
