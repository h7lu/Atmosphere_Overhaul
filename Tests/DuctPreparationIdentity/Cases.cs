using System;
using AtmosphereOverhaul.Simulation;
using Owner = AtmosphereOverhaul.Simulation.DuctPreparationIdentity;
using Response = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Response;
using Stage = AtmosphereOverhaul.Simulation.DuctPreparationIdentity.Stage;
using Input = AtmosphereOverhaul.Simulation.GuardedPortBlock.Input;
using Topology = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Topology;
using Change = AtmosphereOverhaul.Simulation.DynamicOperatorEpoch.Change;

// Detached graph tokens/response arrays, actual linked lifecycle/epoch code.
// No RimWorld objects, transport, factorization or Native dispatch exercised.
internal static class Cases
{
    private static void Check(bool ok,string why) { if(!ok) throw new Exception(why); }
    private static void Reject(Action action,string why)
    {
        try { action(); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains(why),ex.Message); return; }
        throw new Exception("unexpected acceptance: "+why);
    }
    private static Response Prepared() => new Response {
        AirStamp=4, PortIds=new[]{101,102}, PortCells=new[]{6,7}, Components=new[]{0,0},
        Open=new[]{true,true}, Order=new[]{0,1}, Counts=new[]{2}, Starts=new[]{0}, Offsets=new[]{0},
        Y=new[]{2d,-2d,-2d,2d}, F0=new[]{.25d,-.25d}, PaPerUnit=12, FPerQ=1
    };
    private static Owner.Lease Publish(Owner owner,object graph,Response r)
        => owner.Publish(owner.Begin(graph),graph,r);
    private static void Complete(Owner owner,Owner.Lease l,object graph,Response r)
    {
        owner.AcquireSolve(l,graph,r); owner.RequireSolve(l,graph,r);
        var receipt=owner.MarkRecorded(l,graph,r); owner.ConsumeFinish(receipt,graph,r);
        Check(owner.CurrentStage==Stage.Empty,"finish did not retire preparation");
    }
    private static Input Rows() => new Input {
        Width=5,Height=5,Sweeps=1,Mask=new float[25],Alpha=new float[25],Beta=new float[25],
        Pn=new float[25],Rhs=new float[25],X=new float[25],Z=new float[25],
        Ports=new[]{6,7},Y=new double[,]{{2,-2},{-2,2}},F0=new[]{.25d,-.25d},
        PaPerUnit=12,FPerQ=1,CoarseGroups=new[]{new[]{6,7}}
    };
    private static Topology Metadata(Response r,Owner.Lease l) => new Topology {
        AirStamp=r.AirStamp,DuctPrepareSerial=l.Generation,GrilleComponents=r.Components,GrilleOpen=r.Open
    };
    private static void P01()
    {
        var owner=new Owner();var graph=new object();var r=Prepared();var first=Publish(owner,graph,r);
        Check(first.Generation==1,"first generation");Complete(owner,first,graph,r);
        var second=Publish(owner,graph,Prepared());Check(second.Generation==2,"same response reprepare");
        Reject(()=>owner.AcquireSolve(first,graph,r),"stale lease");
        owner.AcquireSolve(second,graph,r);
        var a=Rows();var t=Metadata(r,second);var epoch=new DynamicOperatorEpoch();
        Check(epoch.Observe(a,t)==Change.Initial,"initial epoch");var e=epoch.Current;
        Check(epoch.Observe(a,t)==Change.None&&ReferenceEquals(e,epoch.Current),"no-op epoch");
        owner.RequireSolve(second,graph,r);owner.Reject(second);
    }
    private static void P02()
    {
        var owner=new Owner();var a=new object();var b=new object();var r=Prepared();var old=Publish(owner,a,r);
        Reject(()=>owner.AcquireSolve(old,b,r),"graph mismatch");
        var next=Prepared();next.PortIds=new[]{102,101};next.PortCells=new[]{7,6};next.Order=new[]{1,0};
        next.F0=new[]{-.25d,.25d};var fresh=Publish(owner,b,next);
        Check(fresh.Generation==2,"replacement generation");
        Reject(()=>owner.AcquireSolve(old,b,next),"stale lease");
        Reject(()=>owner.AcquireSolve(fresh,b,r),"response changed");
        Complete(owner,fresh,b,next);
    }
    private static void P03()
    {
        var owner=new Owner();var graph=new object();var r=Prepared();var old=Publish(owner,graph,r);
        Complete(owner,old,graph,r);
        r.Open[0]=false;r.Y=new double[4];r.F0=new double[2];var closed=Publish(owner,graph,r);
        Reject(()=>owner.AcquireSolve(old,graph,r),"stale lease");
        Reject(()=>owner.AcquireSolve(closed,graph,Prepared()),"response changed");
        Complete(owner,closed,graph,r);
        var opened=Publish(owner,graph,Prepared());Check(opened.Generation==3,"reopen generation");
        Reject(()=>owner.AcquireSolve(closed,graph,r),"stale lease");Complete(owner,opened,graph,Prepared());
    }
    private static void P04()
    {
        var owner=new Owner();var graph=new object();var r=Prepared();var old=Publish(owner,graph,r);
        var failed=owner.Begin(graph);Reject(()=>owner.AcquireSolve(old,graph,r),"stale lease");
        owner.Cancel(failed);Check(owner.CurrentStage==Stage.Empty,"cancel stage");
        Reject(()=>owner.Publish(failed,graph,r),"stale attempt");
        var bad=owner.Begin(graph);var malformed=Prepared();malformed.Y[0]=double.NaN;
        Reject(()=>owner.Publish(bad,graph,malformed),"nonfinite Y");
        Check(owner.CurrentStage==Stage.Empty,"failed publish retained state");
        var next=Publish(owner,graph,r);Check(next.Generation==2,"failed attempts incremented generation");
        Check(owner.Begin(null)==null&&owner.CurrentStage==Stage.Empty,"absent graph");
        Reject(()=>owner.AcquireSolve(next,graph,r),"stale lease");
        var pending=owner.Begin(graph);var retry=owner.Begin(graph);
        Reject(()=>owner.Publish(pending,graph,r),"stale attempt");
        var last=owner.Publish(retry,graph,r);Check(last.Generation==3,"retry generation");
        Complete(owner,last,graph,r);
    }
    private static void P05()
    {
        var a=new Owner();var b=new Owner();var graph=new object();var r=Prepared();
        var aa=a.Begin(graph);var bb=b.Begin(graph);
        Reject(()=>b.Publish(aa,graph,r),"stale attempt");
        var la=a.Publish(aa,graph,r);var lb=b.Publish(bb,graph,r);
        Check(la.Generation==lb.Generation,"owner control serial");
        Reject(()=>b.AcquireSolve(la,graph,r),"stale lease");Reject(()=>b.Reject(la),"stale lease");
        a.AcquireSolve(la,graph,r);b.AcquireSolve(lb,graph,r);
        var ra=a.MarkRecorded(la,graph,r);var rb=b.MarkRecorded(lb,graph,r);
        Reject(()=>b.ConsumeFinish(ra,graph,r),"stale receipt");
        a.ConsumeFinish(ra,graph,r);b.ConsumeFinish(rb,graph,r);
    }
    private static void P06()
    {
        var owner=new Owner();var graph=new object();var r=Prepared();var l=Publish(owner,graph,r);
        owner.AcquireSolve(l,graph,r);Reject(()=>owner.Begin(graph),"active transaction");
        // Mutation of every captured field, including aliasing of live arrays,
        // must fail before a caller could perform its synthetic Record write.
        Action<Response>[] mutations={x=>x.PortIds[0]++,x=>x.PortCells[0]++,x=>x.Components[0]++,
            x=>x.Open[0]=false,x=>x.Order[0]++,x=>x.Counts[0]++,x=>x.Starts[0]++,x=>x.Offsets[0]++,
            x=>x.Y[0]+=1,x=>x.F0[0]+=1,x=>x.PaPerUnit+=1,x=>x.FPerQ+=1,x=>x.AirStamp++};
        int writes=0;
        foreach(var mutate in mutations)
        {
            var changed=Prepared();mutate(changed);
            Reject(()=>{owner.MarkRecorded(l,graph,changed);writes++;},"response changed");
        }
        r.Y[0]+=1;Reject(()=>owner.RequireSolve(l,graph,r),"response changed");r.Y[0]-=1;
        Check(writes==0,"bad Record accepted");owner.RequireSolve(l,graph,r);
        var receipt=owner.MarkRecorded(l,graph,r);
        Reject(()=>owner.RequireSolve(l,graph,r),"wrong stage");Reject(()=>owner.Begin(graph),"active transaction");
        Reject(()=>owner.RequireFinish(receipt,new object(),r),"graph mismatch");
        owner.ConsumeFinish(receipt,graph,r);
        Reject(()=>owner.RequireFinish(receipt,graph,r),"stale receipt");Reject(()=>owner.RequireSolve(l,graph,r),"stale lease");
        var fresh=Publish(owner,graph,r);owner.AcquireSolve(fresh,graph,r);var failed=owner.MarkRecorded(fresh,graph,r);
        owner.Reject(fresh);Reject(()=>owner.ConsumeFinish(failed,graph,r),"stale receipt");
    }
    private static void P07()
    {
        var owner=new Owner();var graph=new object();var r=Prepared();var first=Publish(owner,graph,r);
        owner.AcquireSolve(first,graph,r);var a=Rows();var t=Metadata(r,first);var e=new DynamicOperatorEpoch();
        e.Observe(a,t);var old=e.Current;a.X[6]=.5f;
        Check(e.Observe(a,t)==Change.Atmosphere&&e.Current.Version==2,"coefficient epoch");
        Reject(()=>e.RequireCurrent(old,a,t),"stale lease");owner.RequireSolve(first,graph,r);
        var beforeSupport=e.Current;a.CoarseGroups=null;
        Reject(()=>e.RequireCurrent(beforeSupport,a,t),"unobserved operator change");
        // Do not permit mid-solve support reselection. Retire and reprepare.
        owner.Reject(first);r.AirStamp++;
        var second=Publish(owner,graph,r);var newEpoch=new DynamicOperatorEpoch();var next=Metadata(r,second);
        Check(newEpoch.Observe(a,next)==Change.Initial&&newEpoch.Current.Version==1,"new solve epoch");
        Reject(()=>newEpoch.RequireCurrent(beforeSupport,a,next),"stale lease");
        Reject(()=>owner.AcquireSolve(first,graph,r),"stale lease");Complete(owner,second,graph,r);
    }
    private static void Overflow()
    {
        var owner=new Owner(long.MaxValue-1);var graph=new object();var r=Prepared();
        var last=Publish(owner,graph,r);Check(last.Generation==long.MaxValue,"last generation");
        var attempt=owner.Begin(graph);bool rejected=false;
        try { owner.Publish(attempt,graph,r); } catch(OverflowException) { rejected=true; }
        Check(rejected&&owner.CurrentStage==Stage.Empty,"overflow did not fail closed");
        Reject(()=>owner.AcquireSolve(last,graph,r),"stale lease");
    }
    public static void Main()
    {
        Action[] tests={P01,P02,P03,P04,P05,P06,P07,Overflow};
        foreach(var test in tests){test();Console.WriteLine(test.Method.Name+" PASS");}
        Console.WriteLine("8/8 B04b managed preparation cases passed");
    }
}
