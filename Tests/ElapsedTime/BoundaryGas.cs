using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

sealed partial class Trial
{
    // Match the non-bridge branch of MoveDuctGas on four distinct
    // cells. The queued flow is real. Room density reads and writes are local.
    static double Transfer(DuctNetwork graph, DuctGasStep step, float[] cells, bool report,
        double[] field=null, double[] carry=null, bool failAfterTake=false)
    {
        var source=new double[cells.Length];
        var received=new double[cells.Length];
        if(field==null) field=new double[graph.NodeCount];
        if(carry==null) carry=new double[cells.Length];
        double oldHold=graph.KeyNode.Sum(n=>1e-6*field[n]), oldCarry=carry.Sum();
        var netVolume=new double[graph.KeyCount];
        double before=cells.Sum(v=>(double)v), taken=0, rounding=0;
        for(int i=0;i<cells.Length;i++)
        {
            double volume=step.GrilleQ[i]*step.Dt;
            netVolume[graph.GrilleKey[i]]+=volume;
            if(volume<=0) continue;
            double take=cells[i]*volume/DuctNetwork.CellVolume*DuctNetwork.Pstd/step.PortAbs[i];
            Check(take>0 && take<cells[i],"interior gas take");
            source[i]=take/volume;
            taken+=take;
            double after=cells[i]-take;
            cells[i]=(float)after;
            rounding+=cells[i]-after;
            if(failAfterTake) throw new InvalidOperationException("injected gas take fault");
        }
        for(int i=0;i<graph.ChainCount;i++)
        {
            double volume=step.ChainQ[i]*step.Dt;
            netVolume[graph.ChainStart[i]]-=volume;
            netVolume[graph.ChainEnd[i]]+=volume;
        }
        Check(netVolume.All(v=>Math.Abs(v)<1e-10),"gas signed volume per key");
        graph.Advect(new[]{field},1,new[]{source},new[]{received},step.ChainQ,
            step.GrilleQ,step.Amount,step.Dt,step.Substeps);
        for(int i=0;i<cells.Length;i++)
        {
            Check(received[i]>=0 && (step.GrilleQ[i]<0 || received[i]==0),"gas direction");
            double total=carry[i]+received[i];
            double give=Math.Min(total,Math.Max(0,100f-cells[i]));
            carry[i]=total-give;
            double after=cells[i]+give;
            Check(after<=100 && carry[i]>=0,"gas cap");
            cells[i]=(float)after;
            rounding+=cells[i]-after;
        }
        // Sum the implicit key mixing equations. Advect uses a 1e-6
        // concentration hold per key, not NodeAmount.
        double hold=graph.KeyNode.Sum(n=>1e-6*field[n])-oldHold;
        double imbalance=graph.KeyNode.Select((n,k)=>netVolume[k]*field[n]).Sum();
        double given=received.Sum();
        double residual=cells.Sum(v=>(double)v)-before+hold+imbalance-rounding+carry.Sum()-oldCarry;
        Check(given>0 && Math.Abs(taken-given-hold-imbalance)<1e-12 &&
            Math.Abs(residual)<1e-12,"continuous gas budget");
        // TransferDuctState copies concentrations, including non-key samples.
        // Compare that storage convention with the actual mixing equation.
        double sampled=field.Zip(step.Amount,(c,v)=>c*v).Sum();
        if(report) Check(hold>0 && sampled>hold && Math.Abs(taken-given-sampled)>1e-6,"distinct storage conventions");
        if(report) Console.WriteLine($"node-weighted sample={sampled:R} gas take={taken:R} give={given:R} hold={hold:R} rounding={rounding:R} residual={residual:R}");
        return given;
    }

    static DuctGasStep GasReceipt(Trial x)
    {
        var owner=x.net;
        return new DuctGasStep {
            ChainQ=(double[])owner.ChainQ.Clone(), GrilleQ=(double[])owner.GrilleQ.Clone(),
            Amount=(double[])owner.NodeAmount.Clone(), Dt=owner.LastDt,
            Substeps=owner.Substeps(owner.ChainQ,owner.GrilleQ,owner.NodeAmount,owner.LastDt),
            PortAbs=x.ports.Select(c=>(double)Math.Max(1000f,Ambient+x.p[c])).ToArray()
        };
    }

    static void BoundaryGas()
    {
        var x=new Trial();
        x.Step(6,6);
        var owner=x.net;
        var step=GasReceipt(x);
        Check(step.GrilleQ.Min()<0 && step.GrilleQ.Max()>0 && Math.Abs(step.GrilleQ.Sum()*step.Dt)<1e-10,
            "bidirectional gas witness");
        lock(owner.GasLock) owner.PendingGas.Add(step);
        // Two independent orderings of the same emission and one Finish.
        // Read density from the sealed interval first. Apply later additions
        // to the drained state, never restore a stale copy over new inputs.
        var ordered=new float[]{20,15,10,5};
        var live=(float[])ordered.Clone();
        int inlet=Array.IndexOf(step.GrilleQ,step.GrilleQ.Max());
        live[inlet]+=8;
        DuctGasStep receipt;
        lock(owner.GasLock)
        {
            receipt=owner.PendingGas.Single();
            owner.PendingGas.Clear();
        }
        double timely=Transfer(owner,receipt,ordered,true);
        ordered[inlet]+=8;
        double early=Transfer(owner,receipt,live,false);
        Check(early>timely && !live.SequenceEqual(ordered),"late emission must expose live-read hazard");
        Console.WriteLine($"next-interval +8 at inlet {inlet}, excess gas delivered with live drain={early-timely:R}");
        GasEscrow(x,receipt,inlet);
    }

    static void GasEscrow(Trial x, DuctGasStep first, int inlet)
    {
        var owner=x.net;
        int outlet=Array.IndexOf(first.GrilleQ,first.GrilleQ.Min());
        var recipient=owner.Grilles[outlet];
        var cells=new float[]{20,15,10,5};
        cells[outlet]=100;
        // A separate request buffer holds additions until the old drain.
        var pending=new float[4];
        pending[inlet]=8;
        var field=owner.GasConc["test"]=new double[owner.NodeCount];
        var carry=owner.GasGiveCarry["test"]=new double[4];
        var reference=(float[])cells.Clone();
        var refField=new double[field.Length];
        var refCarry=new double[4];
        Transfer(owner,first,reference,false,refField,refCarry);
        reference[inlet]+=8;

        // The old graph stays alive. Do not redirect a pending give to
        // another graph, even one with the same grille IDs and coordinates.
        bool failed=false;
        bool Drain(DuctNetwork current, bool inject=false)
        {
            if(failed || !ReferenceEquals(current,owner) || owner.PendingGas.Count==0) return false;
            var step=owner.PendingGas.Single();
            owner.PendingGas.Clear();
            try
            {
                Transfer(owner,step,cells,false,field,carry,inject);
                for(int i=0;i<cells.Length;i++)
                {
                    Check(cells[i]+pending[i]<=100,"emission needs separate capacity handling");
                    cells[i]+=pending[i];
                    pending[i]=0;
                }
                return true;
            }
            catch(InvalidOperationException) { failed=true; throw; }
        }
        owner.PendingGas.Add(first);
        Check(Drain(owner) && !Drain(owner) && pending.Sum()==0 && cells.SequenceEqual(reference) &&
            field.SequenceEqual(refField) && carry.SequenceEqual(refCarry),"sealed emission order");
        double held=carry[outlet];
        Check(held>0 && held<1 && cells[outlet]==100 && carry.Sum()==held,"undelivered give");
        // A separately metered withdrawal creates one unit of receiver room.
        cells[outlet]-=1;
        x.Step(12,12);
        var second=GasReceipt(x);
        owner.PendingGas.Add(second);
        var replacement=new Trial().net;
        Check(replacement.Grilles[outlet].Id==recipient.Id && !Drain(replacement) &&
            owner.PendingGas.Count==1 && carry[outlet]==held,"replacement cannot take escrow");
        var noEscrow=(float[])cells.Clone();
        Transfer(owner,second,noEscrow,false,refField);
        Check(Drain(owner) && !Drain(owner) && carry.Sum()==0 &&
            Math.Abs((double)cells[outlet]-noEscrow[outlet]-held)<8e-6,"one escrow release within float rounding");
        Console.WriteLine($"sealed +8, retained give={held:R}, released delta={(double)cells[outlet]-noEscrow[outlet]:R}");

        // A fault after a room write is terminal. The mutated state cannot
        // be committed or retried. Keep later input separate for diagnosis.
        x.Step(12,12);
        owner.PendingGas.Add(GasReceipt(x));
        pending[inlet]=1;
        var before=(float[])cells.Clone();
        try { Drain(owner,true); }
        catch(InvalidOperationException e) when(e.Message=="injected gas take fault") { }
        var partial=(float[])cells.Clone();
        Check(failed && !before.SequenceEqual(partial) && !Drain(owner) &&
            cells.SequenceEqual(partial) && pending[inlet]==1,"partial drain quarantine");
    }
}
