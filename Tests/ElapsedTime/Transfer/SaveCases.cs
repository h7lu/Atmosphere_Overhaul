using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    void CheckSave(DuctNetwork a)
    {
        // Exercise the real Legacy capture and null-predecessor load, without
        // the XML layer. A fully collected graph still loses unrepresented data.
        Need(a.PendingGas.Count==0 && !a.Prepared,"save witness state");
        ductSaved=CaptureDuctCells(a);
        ductGrilleFlowSaved=a.Grilles.Select((g,i)=>(g.Id,Q:(float)a.GrilleQ[i]))
            .ToDictionary(x=>x.Id,x=>x.Q);
        var loaded=Line(reverse:true);
        TransferDuctState(null,loaded);
        Need(loaded.GrilleQ.SequenceEqual(a.GrilleQ.Reverse()) && Inventory(a)==Inventory(loaded) &&
            loaded.FanSpin(0)==0 && a.FanSpin(0)>0 &&
            loaded.GasGiveCarry.Count==0 && a.GasGiveCarry["tracer"][1]==.5 &&
            loaded.GasTakeCarry.Count==0 && a.GasTakeCarry["tracer"][0]==.25,
            "Legacy save field omissions");

        CheckDelivery();
    }

    static string Persist(string payload,bool legacy=false)
    {
#if RW17_SCRIBE
        return RoundTrip(payload,legacy);
#else
        return legacy ? null : payload;
#endif
    }

    void CheckDelivery()
    {
        var graph=Line();
        int port=graph.Grilles[1].Port;
        var ledger=DuctDeliveries.Restore(7,11,5,Persist(null,true));
        graph.GasTakeCarry["smoke"]=new[]{.25,0,0,0};
        graph.GasGiveCarry["smoke"]=new[]{0d,.5,0,0};
        graph.GasGiveCarry["vapor"]=new[]{0d,.00075,0,double.NaN};
        Need(!ledger.Collect(7,graph,true) && ledger.Due(port,"smoke")==0 &&
            graph.GasGiveCarry["smoke"][1]==.5,"invalid last entry leaves old ownership");
        graph.GasGiveCarry["vapor"][3]=0;
        graph.PendingGas.Add(new DuctGasStep());
        Need(!ledger.Collect(7,graph,true),"pending transport");
        graph.PendingGas.Clear();
        Need(!ledger.Collect(7,graph,false) && !ledger.Collect(8,graph,true),"collection ownership");
        Need(ledger.Collect(7,graph,true) && ledger.Collect(7,graph,true) &&
            graph.GasGiveCarry.Count==0 && graph.GasTakeCarry["smoke"][0]==.25 &&
            ledger.Due(port,"smoke")==.5,"give handed off exactly once");
        var replaced=Line();
        replaced.Grilles[1].Id+=100;
        Need(Migrate(ref graph,replaced,true,out var edit) && graph.GasGiveCarry.Count==0 &&
            graph.GasTakeCarry["smoke"][0]==.25,"retire recipient without moving a request");
        // Remove the last graph. The take was never debited, so it cannot
        // turn into a payment. Record its retirement separately.
        double retiredRequest=graph.GasTakeCarry["smoke"].Sum();
        graph=null;
        Need(retiredRequest==.25 && ledger.Due(24,"smoke")==0,"discard unspent request");
        string snapshot=ledger.Capture();
        var restored=DuctDeliveries.Restore(7,11,5,Persist(snapshot));
        Need(restored.Capture()==snapshot,"lossless delivery snapshot");

        float current=10;
        double Pay(int owner,int cell,string gas,bool open,float cap=255) =>
            restored.Pay(owner,cell,gas,open,gas=="smoke",cap,()=>current,v=>current=v);
        Need(Pay(7,port,"smoke",true)==0,"integer fraction held without graph");
        var incoming=Line(reverse:true);
        incoming.Grilles[2].Id+=500;
        incoming.GasGiveCarry["smoke"]=new[]{0d,0,.75,0};
        Need(restored.Collect(7,incoming,true) && restored.Due(port,"smoke")==1.25,"aggregate across IDs");
        Need(Pay(7,port,"smoke",false)==0 && Pay(7,port,"smoke",true,10)==0 &&
            Pay(8,port,"smoke",true)==0 && Pay(7,port+1,"smoke",true)==0 &&
            Pay(7,port,"other",true)==0 && current==10,"blocked, full and unrelated");
        Need(Pay(7,port,"smoke",true)==1 && current==11,"one payment");
        restored=DuctDeliveries.Restore(7,11,5,Persist(restored.Capture()));
        Need(Pay(7,port,"smoke",true)==0 && restored.Due(port,"smoke")==.25,"no replay after load");

        current=0;
        Need(Pay(7,port,"vapor",true)==0,"subthreshold managed save");
        current=3;
        double paid=Pay(7,port,"vapor",true);
        Need(paid>0 && paid==(double)current-3 && paid+restored.Due(port,"vapor")==.00075 &&
            Pay(7,port,"vapor",true)==0,"float remainder");
        Need(ledger.Capture()==snapshot,"reload is detached");
        var exact=DuctDeliveries.Restore(7,11,5,Persist(restored.Capture()));
        Need(exact.Due(port,"vapor")==restored.Due(port,"vapor") && exact.Due(port,"vapor")>0,
            "nonbinary remainder survives");
        var other=new DuctDeliveries(8,11,5);
        Need(other.Due(port,"smoke")==0 && !restored.Collect(8,incoming,true),"map isolation");
        foreach(string bad in new[]{"","2:7:11:5:0","1:7:5:11:0","1:8:11:5:0","1:7:11:5:1",
            "1:7:11:5:1|55:x:1","1:7:11:5:1|0:x:NaN","1:7:11:5:1|0:x:-1","1:7:11:5:2|0:x:1|0:x:1"})
        {
            try { DuctDeliveries.Restore(7,11,5,bad); }
            catch(FormatException) { continue; }
            throw new Exception("accepted corrupt delivery");
        }
        var fault=DuctDeliveries.Restore(7,11,5,snapshot);
        current=1;
        try
        {
            fault.Pay(7,port,"vapor",true,false,100,()=>current,v=>{
                current=v;
                Need(!fault.Collect(7,incoming,true),"reentrant collection");
                throw new ApplicationException();
            });
        }
        catch(ApplicationException) {}
        Need(current>1 && fault.Pay(7,port,"vapor",true,false,100,()=>current,v=>current=v)==0,
            "partial write quarantined");
        bool blocked=false;
        try { fault.Capture(); } catch(InvalidOperationException) { blocked=true; }
        Need(blocked,"no save after partial write");
        Console.WriteLine("PASS map handoff, reload, capacity, float and bridge, invalid payloads and terminal failure");
#if RW17_SCRIBE
        OldMap();
        new Receiver().Test();
        CheckStockSaveOrder();
        ExitCases();
#endif
    }
}
