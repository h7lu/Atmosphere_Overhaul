using System;
using System.Collections.Generic;
using System.Linq;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.RimWorld;
using UnityEngine;
using RimWorld;
using System.Text;

namespace UnityEngine { public static class Mathf { public static float Clamp(float v,float a,float b)=>Math.Max(a,Math.Min(b,v)); public static float Max(float a,float b)=>Math.Max(a,b); } }

namespace Verse
{
    public sealed class IntVec3 { public int x; public IntVec3(int x) { this.x=x; } }
    public sealed class Rot { public IntVec3 FacingCell=new IntVec3(1); }
    public sealed class Map { public Building[] Edifices; public EdificeGrid edificeGrid=new EdificeGrid(); public Lister listerBuildings=new Lister(); public List<Building> Colonist=new(), Other=new(); public CellIndices cellIndices=new CellIndices(); public AtmosphereOverhaul.RimWorld.AtmosphereMapComponent Component; public T GetComponent<T>() where T:class=>Component as T; }
    public sealed class EdificeGrid { public Building[] InnerArray; }
    public sealed class Lister { public List<Building> allBuildingsColonist=new(),allBuildingsNonColonist=new(); }
    public sealed class CellIndices { public int CellToIndex(IntVec3 p)=>p.x; }
    public class Thing { public bool Spawned=true; public Map Map; public int thingIDNumber; public IntVec3 Position; public Rot Rotation=new Rot(); }
    public class Building:Thing { public Def def=new Def(); public int HitPoints=300; public CompAirVent vent; public T GetComp<T>() where T:class => vent as T; }
    public sealed class Size { public int x=1,z=1; }
    public sealed class Def { public FillCategory Fillage=FillCategory.Full; public Size size=new Size(); public bool HasComp(Type t)=>vent && t==typeof(CompAirVent); public bool vent=true, useHitPoints=true; public BDef building=new BDef(); }
    public sealed class BDef { public bool isEdifice=true, isNaturalRock; }
    public enum FillCategory { Full, Partial }
}
namespace RimWorld { public class Building_Door:Verse.Building { public bool Open; } public sealed class CompPowerTrader {} }
namespace AtmosphereOverhaul.Buildings
{
    using Verse;
    public sealed class CompAirVent
    {
        public Building parent;
        public bool IsOpen;
        public float SpeedLimit => speedLimit<0?props.defaultSpeedLimit:speedLimit;
        public float MaxSpeedLimit => props.maxSpeedLimit;
        public float speedLimit=-1;
        public VentProps props=new VentProps();
        private VentProps Props { get { return props; } }
        public AtmosphereOverhaul.RimWorld.AtmosphereMapComponent ownerRef;
        // VENT_METHODS
    }
    public sealed class VentProps { public float maxSpeedLimit=20,defaultSpeedLimit=10; }
}
namespace AtmosphereOverhaul.Simulation
{
    public sealed class BuildingAtmosphereExtension
    {
        public bool airPassable;
        public float airLeakFactor=1f, heatExchangeFactor=1f;
        public static BuildingAtmosphereExtension For(Verse.Def def)=>new BuildingAtmosphereExtension();
    }
    public sealed class LocalAtmosphereEngine
    {
        public int Size=8, Width=4, Height=2;
        public float[] ObstacleMask=new float[8];
        public VentCells Vents;
        public sealed class VentCells { public int Count; public int[] Cell, Face; public bool[] AxisX; public float[] Limit, Conductance; }
        public WallLeakPairs WallLeak;
        public sealed class WallLeakPairs { public int Count; public int[] A, B; public float[] AirConductance, HeatConductance; }
        public static float VentInitialConductance=.01f;
    }
}
namespace AtmosphereOverhaul.RimWorld
{
    using Verse;
    using AtmosphereOverhaul.Buildings;
    using AtmosphereOverhaul.Simulation;
    public sealed class RecoveryState
    {
        public int MainThread=System.Environment.CurrentManagedThreadId, Observed=5, Committed=0, Generation;
        public bool Active;
        public Queue<Cut> Inputs=new();
        public Queue<Sample> Environment=new();
        public sealed class Cut { public int Generation, End; public bool Claimed; }
        public sealed class Sample { public LocalAtmosphereEngine.WallLeakPairs Wall; }
        private const int PartialInterval=5;
        // REBIND
    }
    public sealed class Builder { internal Dictionary<int,float> ServedVents; }
    internal static class AffineCycleFence
    {
        internal static bool CanRefreshInputs(int committed, int observed, int count, bool active, bool claimed,
            int headEnd, int notification, int now, int interval) => true;
    }
    public sealed partial class AtmosphereMapComponent
    {
        internal Map map; internal LocalAtmosphereEngine engine=new LocalAtmosphereEngine(); internal RecoveryState recovery=new RecoveryState();
        internal Builder maskBuilder=new Builder(); internal string intervalSaved="R2|AQ==|AQ==|AQ=="; internal int CurrentGameTick=10;
        internal bool recoveryVentRefresh, masksDirty, dirty; internal Exception ordinaryCycleFailure;
        internal int OfferedCell=-1;
        private const int PartialInterval=5;
        private readonly object engineLock=new(), continuousSourcesLock=new(), incomingDeltasLock=new();
        private readonly List<int> apiRegions=new(), pendingShipAir=new();
        private readonly DuctNetwork ductNetwork=new();
        private readonly GasManager gasManager=new();
        private object boundedDuctCycle, simulationTask, patchSimulationTask=null;
        private bool vacuumSeedPending=false, legacyLoadSeedPending=false, staleAirSeedPending=false;
        private int recoveryDirtyTick=5;
        private float[] previousObstacleMask;
        private sealed class DuctNetwork
        {
            public (int Port, int Id)[] Grilles=Array.Empty<(int,int)>();
            public object GasGiveCarry=new(), GasTakeCarry=new();
        }
        private sealed class GasManager { public DuctNetwork Ducts; public object PendingGasTask=null; public bool HasPendingDuctGas; }
        internal void Refresh(bool collecting=false)
        {
            gasManager.Ducts=ductNetwork;
            gasManager.HasPendingDuctGas=collecting;
            boundedDuctCycle=simulationTask=collecting ? new object() : null;
            lock (engineLock) RefreshRecoveryMap(collecting);
        }
        private bool BoundedReceiversIntact() => true;
        private bool ReceivesOffer(int cell, bool collecting) => cell==OfferedCell;
        private float ReadRecoveryCell(int cell) => engine.ObstacleMask[cell];
        private static Action WatchRecoveryCarry(object carry) => () => {};
        private static void RequireFiniteRecoveryReset(int cell,bool open,float before) {}
        private void RefreshWallLeak()
        {
            engine.WallLeak=WallLeakBuilder.Build(map,engine);
            projectedVentWall=null;
        }
        private void RefreshCachedMapDataUnsafe()
        {
            previousObstacleMask=engine.ObstacleMask;
            engine.ObstacleMask=MapObstacleMaskBuilder.PreviewRecoveryMask(map,maskBuilder.ServedVents);
            new MapObstacleMaskBuilder {ServedVents=maskBuilder.ServedVents}.Apply(map,engine);
            masksDirty=false;
        }
        internal void ReadVents() => ventHistory = RecoveryVentHistory.Unwrap(ref intervalSaved, engine.Size, CurrentGameTick);
        private RecoveryVentHistory ventHistory; private LocalAtmosphereEngine.WallLeakPairs projectedVentWall;
        internal bool PendingVents => ventHistory!=null && ventHistory.Changes.Count!=0;
        internal RecoveryVentHistory History => ventHistory;
        internal void MarkCachedMapDataDirty(){dirty=true;}
        internal void LatchOrdinaryCycleFailure(Exception e){ordinaryCycleFailure=e;}
        internal static bool IsFinite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
        // COMPONENT_METHODS
    }
    public sealed class MapObstacleMaskBuilder
    {
        internal Dictionary<int,float> ServedVents;
        public static bool AirCanMoveThrough(Building b)=>b==null || b.def.Fillage!=FillCategory.Full || (b.vent?.IsOpen ?? false) || b is global::RimWorld.Building_Door d && d.Open;
        // MAP_METHODS
        public void Apply(Map map, LocalAtmosphereEngine e)
        {
            var mask=PreviewRecoveryMask(map,ServedVents);
            var roof=new float[mask.Length]; var damp=new float[mask.Length]; var fx=new float[mask.Length]; var fz=new float[mask.Length];
            for(int i=0;i<mask.Length;i++){ if(mask[i]>0) damp[i]=.001f; if(i%4<3)fx[i]=mask[i]*(i+1<mask.Length?mask[i+1]:0); if(i+4<mask.Length)fz[i]=mask[i]*mask[i+4]; }
            BuildVents(map,e,map.Edifices,mask,roof,damp,fx,fz);
            if(!mask.SequenceEqual(PreviewRecoveryMask(map,ServedVents))) throw new Exception("preview/build mask disagreement");
        }
    }
}

static class Program
{
    static void Need(bool value,string message){if(!value)throw new Exception(message);}
    static Verse.Map NewMap(out Verse.Building served,out Verse.Building liveClosed)
    {
        var map=new Verse.Map{Edifices=new Verse.Building[8]}; map.edificeGrid.InnerArray=map.Edifices;
        served=new Verse.Building{thingIDNumber=11,Position=new Verse.IntVec3(2),Map=map,vent=new CompAirVent{IsOpen=true}};
        liveClosed=new Verse.Building{thingIDNumber=22,Position=new Verse.IntVec3(5),Map=map,vent=new CompAirVent{IsOpen=false,speedLimit=0}};
        served.vent.parent=served; liveClosed.vent.parent=liveClosed;
        map.Edifices[2]=served; map.Edifices[5]=liveClosed; map.Colonist.Add(served);map.Other.Add(liveClosed); map.listerBuildings.allBuildingsColonist.Add(served);map.listerBuildings.allBuildingsNonColonist.Add(liveClosed);return map;
    }
    static void Main()
    {
        Verse.Building served, closed; var map=NewMap(out served,out closed);
        var c=new AtmosphereOverhaul.RimWorld.AtmosphereMapComponent{map=map};
        map.Component=c;
        c.engine.Vents=new AtmosphereOverhaul.Simulation.LocalAtmosphereEngine.VentCells{Count=1,Cell=new[]{2},AxisX=new[]{true},Limit=new[]{10f},Conductance=new[]{.5f,1f},Face=new[]{1,2}};
        served.vent.IsOpen=true;
        // Actual component command callback records through actual map method.
        c.masksDirty = true;
        served.vent.ApplySpeedLimit(10);
        served.vent.IsOpen=false; served.vent.ApplySpeedLimit(0);
        Need(c.PendingVents,"ApplySpeedLimit did not record the command");
        Need(c.History.Changes.Count==1 && c.History.Changes[0].Limit==0 && c.History.Changes[0].Tick==10,
            "same-tick close did not supersede the earlier positive limit");
        var door=new global::RimWorld.Building_Door{Map=map,thingIDNumber=77,Position=new Verse.IntVec3(6)};
        door.def.vent=false;
        map.Edifices[6]=door;
        Need(c.RecordRecoveryDoor(door,false) && c.History.Changes.Count==1,"unchanged door disturbed timeline");
        door.def.size.x=2;
        Need(!c.RecordRecoveryDoor(door,false),"unsupported door override");
        door.def.size.x=1;
        door.Open=true;
        c.engine.ObstacleMask[6]=1;
        Need(!c.RecordRecoveryDoor(door,false) && c.History.Changes.Count==1 &&
            AtmosphereOverhaul.RimWorld.MapObstacleMaskBuilder.PreviewRecoveryMask(map,c.ServedOpeningLimits(c.History))[6]==1,
            "new door invented a closed baseline before construction refresh");
        c.engine.ObstacleMask[6]=0;
        Need(c.RecordRecoveryDoor(door,false) && c.History.Changes.Count==2,"missing pending door");
        var limits = c.ServedOpeningLimits(c.History);
        var concurrent = AtmosphereOverhaul.RimWorld.MapObstacleMaskBuilder.PreviewRecoveryMask(map, limits);
        Need(concurrent[6] == 0 && concurrent[2] == 1 && limits[served.thingIDNumber] == 10 &&
            c.History.Changes.Count == 2 && door.Open && !served.vent.IsOpen, "construction consumed pending controls");
        c.masksDirty = false;
        var wrapped=c.WithVentHistory("R2|AQ==|AQ==|AQ==",10);
        c.intervalSaved=wrapped;
        // Live state now reflects a newer close; the served projection must retain the saved open vent.
        served.vent.IsOpen=false;
        c.ReadVents(); c.PrepareSavedVents();
        Need(c.maskBuilder.ServedVents[served.thingIDNumber]==10,"cold pre-rebuild lost older open baseline");
        Need(c.maskBuilder.ServedVents.ContainsKey(served.thingIDNumber),"pending close missing from served projection");
        var preview=AtmosphereOverhaul.RimWorld.MapObstacleMaskBuilder.PreviewRecoveryMask(map,c.maskBuilder.ServedVents);
        Need(preview[6]==0 && door.Open && AtmosphereOverhaul.RimWorld.MapObstacleMaskBuilder.PreviewRecoveryMask(map)[6]==1,
            "newer live door changed served state");
        Need(preview[2]==1 && preview[5]==0,"served/open vs live/closed mask incorrect");
        var builder=new AtmosphereOverhaul.RimWorld.MapObstacleMaskBuilder{ServedVents=c.maskBuilder.ServedVents};
        builder.Apply(map,c.engine);
        Need(c.engine.Vents!=null && c.engine.Vents.Count==1 && c.engine.Vents.Cell[0]==2,"rebuild omitted served open vent");
        c.engine.Vents.Conductance[0]=c.engine.Vents.Conductance[1]=.01f;
        c.RestoreSavedVents();
        Need(c.engine.Vents.Conductance[0]==.5f && c.engine.Vents.Conductance[1]==1f,"restore lost asymmetric face coefficients");
        door.thingIDNumber=78;
        bool doorRefused=false; c.intervalSaved=wrapped;
        try { c.ReadVents(); c.PrepareSavedVents(); } catch(InvalidOperationException) { doorRefused=true; }
        Need(doorRefused,"door replacement accepted");
        door.thingIDNumber=77;
        bool refused=false; c.intervalSaved=wrapped; served.thingIDNumber=33; try{c.ReadVents(); c.PrepareSavedVents();}catch{refused=true;}
        Need(refused,"replacement identity accepted");
        RefreshOpenings();
        RefreshWallConductance();
        Console.WriteLine("PASS linked vent commands, settled removal and replacement, preflight, wall snapshots, and cold restore");
    }

    static Building_Door Door(Verse.Map map, int id, int cell, bool open)
    {
        var door=new Building_Door {Map=map, thingIDNumber=id, Position=new Verse.IntVec3(cell), Open=open};
        door.def.vent=false;
        return door;
    }

    static void RefreshOpenings()
    {
        var map=NewMap(out var vent,out var unrelated);
        var c=new AtmosphereMapComponent {map=map};
        c.recovery.Observed=0;
        map.Component=c;
        var oldDoor=Door(map,77,6,false);
        map.Edifices[6]=oldDoor;
        c.engine.ObstacleMask=MapObstacleMaskBuilder.PreviewRecoveryMask(map);
        new MapObstacleMaskBuilder().Apply(map,c.engine);
        oldDoor.Open=true;
        Need(c.RecordRecoveryDoor(oldDoor,false),"missing pending door");
        vent.vent.IsOpen=false;
        vent.vent.ApplySpeedLimit(0);
        Need(c.History.Changes.Count==2,"missing pending vent");
        map.Edifices[6]=null;
        oldDoor.Spawned=false;
        vent.Spawned=false;
        map.Edifices[2]=new Verse.Building {Map=map, Position=vent.Position};
        map.Edifices[2].def.vent=false;
        map.listerBuildings.allBuildingsColonist.Remove(vent);
        c.masksDirty=true;

        // An actual source-cell check in refresh rejects the entire edit.
        c.OfferedCell=6;
        var original=c.History;
        try { c.Refresh(); throw new Exception("refresh accepted changed source cell"); }
        catch (InvalidOperationException failure)
        {
            Need(failure.Message.Contains("source cell 6"),"did not reach the edited source guard: "+failure.Message);
        }
        Need(c.History==original && c.History.Changes.Count==2 && c.engine.ObstacleMask[2]==1 &&
            c.engine.Vents.Count==1 && c.engine.Vents.Cell[0]==2,"rejected edit changed history or served vent");

        var replacement=Door(map,78,6,true);
        map.Edifices[6]=replacement;
        Need(!c.RecordRecoveryDoor(replacement,false) && c.ordinaryCycleFailure==null && c.History==original,
            "replacement attached its edit to the removed door or latched failure");
        c.OfferedCell=-1;
        c.Refresh();
        Need(!c.PendingVents && c.engine.ObstacleMask[2]==0 && c.engine.ObstacleMask[6]==1,
            "refresh did not install vent removal and the replacement door's live state");
        replacement.Open=false;
        Need(c.RecordRecoveryDoor(replacement,true) && c.History.Changes.Single().Id==78,
            "replacement could not record its own command after refresh");
        map.Edifices[6]=null;
        replacement.Spawned=false;
        c.masksDirty=true;
        c.Refresh();
        Need(!c.PendingVents,"empty former door cell retained pending history");

        // A same-cell vent replacement still fails live-owner validation.
        map.Edifices[5].vent.IsOpen=true;
        unrelated.vent.ApplySpeedLimit(10);
        var changedVent=new Verse.Building {Map=map, thingIDNumber=23, Position=unrelated.Position};
        changedVent.vent=new CompAirVent {parent=changedVent, IsOpen=true};
        unrelated.Spawned=false;
        map.Edifices[5]=changedVent;
        map.listerBuildings.allBuildingsNonColonist.Clear();
        map.listerBuildings.allBuildingsNonColonist.Add(changedVent);
        c.masksDirty=true;
        try { c.Refresh(); throw new Exception("refresh accepted a different vent"); }
        catch (InvalidOperationException failure)
        {
            Need(failure.Message=="Replaced vent receiver.","different vent hit the wrong guard");
        }
        Need(c.History.Changes.Single().Id==22,"rejected replacement lost the original vent command");
    }

    static void RefreshWallConductance()
    {
        var map=new Verse.Map {Edifices=new Verse.Building[21]};
        map.edificeGrid.InnerArray=map.Edifices;
        var wall=new Verse.Building {Map=map, Position=new Verse.IntVec3(10)};
        wall.def.vent=false;
        map.Edifices[10]=wall;
        var c=new AtmosphereMapComponent {map=map};
        c.engine.Width=7;
        c.engine.Height=3;
        c.engine.Size=21;
        c.engine.ObstacleMask=MapObstacleMaskBuilder.PreviewRecoveryMask(map);
        c.engine.WallLeak=WallLeakBuilder.Build(map,c.engine);
        var active=c.WallAtCut();
        wall.HitPoints/=2;
        c.masksDirty=true;
        var queued=c.WallAtCut();
        c.recovery.Active=true;
        c.recovery.Observed=c.CurrentGameTick;
        c.recovery.Inputs.Enqueue(new RecoveryState.Cut {Claimed=true, End=5});
        c.recovery.Inputs.Enqueue(new RecoveryState.Cut {End=10});
        c.recovery.Environment.Enqueue(new RecoveryState.Sample {Wall=active});
        c.recovery.Environment.Enqueue(new RecoveryState.Sample {Wall=queued});
        c.Refresh(collecting:true);
        Need(active.AirConductance.Single()==1f && queued.AirConductance.Single()==2f &&
            c.recovery.Environment.First().Wall==active && c.recovery.Environment.Last().Wall==queued &&
            c.engine.ObstacleMask[10]==0 && c.engine.WallLeak.AirConductance.Single()==2f,
            "same-mask refresh lost the observed wall conductance or rewrote the active cut");
    }
}
