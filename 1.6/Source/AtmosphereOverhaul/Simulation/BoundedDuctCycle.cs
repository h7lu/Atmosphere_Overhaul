#if RW17
using System;

namespace AtmosphereOverhaul.Simulation
{
    // One ordinary active cycle. Task completion transfers ownership to
    // the collector. A failed transition leaves the original queue intact.
    internal sealed class BoundedDuctCycle
    {
        private enum Phase { AwaitingFinish, Queued, Collecting, Complete, Failed }
        private Phase phase;
        private readonly DuctNetwork owner;
        private DuctGasStep queued;
        private double[] amount, portAbs;
        private int substeps;

        internal BoundedDuctCycle(DuctNetwork graph)
        {
            Need(graph!=null && graph.BoundedOwnsTransport && !graph.Prepared, "unsettled graph");
            owner=graph;
            lock(owner.GasLock) Need(owner.PendingGas.Count==0, "prior pending transport");
        }

        private void Need(bool valid,string detail)
        {
            if(valid) return;
            phase=Phase.Failed;
            throw new InvalidOperationException("Bounded duct cycle: "+detail);
        }

        private void CheckCopy(double[] copy,double[] original,bool positive=false)
        {
            Need(copy!=null && copy!=original && copy.Length==original.Length,"missing detached payload");
            for(int i=0;i<copy.Length;i++)
                Need(double.IsFinite(copy[i]) && copy[i]==original[i] && (!positive || copy[i]>0),
                    "invalid Finish payload");
        }

        private void CheckPayload(DuctGasStep step)
        {
            Need(owner.Recorded && !owner.Prepared && step!=null && step.Substeps>0 &&
                double.IsFinite(step.Dt) && step.Dt>0 && step.Dt==owner.LastDt &&
                owner.Skies.Length==0 && step.SkyQ==null &&
                double.IsFinite(owner.FPerQ) && owner.FPerQ>0 &&
                step.PortAbs?.Length==owner.Grilles.Length, "missing or inconsistent Finish");
            CheckCopy(step.ChainQ,owner.ChainQ);
            CheckCopy(step.GrilleQ,owner.GrilleQ);
            CheckCopy(step.Amount,owner.NodeAmount,true);
            for(int g=0;g<step.GrilleQ.Length;g++)
                Need(step.GrilleQ[g]==owner.FRecorded[g]/owner.FPerQ &&
                    double.IsFinite(step.PortAbs[g]) && step.PortAbs[g]>=1000, "Record or port mismatch");
        }

        internal void Enqueue(DuctNetwork graph,DuctGasStep step)
        {
            lock(owner.GasLock)
            {
                Need(phase==Phase.AwaitingFinish && graph==owner && owner.PendingGas.Count==0,
                    "stale or duplicate publication");
                CheckPayload(step);
                Need(step.Amount!=owner.GasAmountRef, "reused amount receipt");
                portAbs=(double[])step.PortAbs.Clone();
                substeps=step.Substeps;
                amount=step.Amount;
                queued=step;
                owner.PendingGas.Add(step);
                phase=Phase.Queued;
            }
        }

        private void CheckQueued(DuctNetwork graph,DuctNetwork receiver,bool ready)
        {
            Need(phase==Phase.Queued && graph==owner && receiver==owner && ready &&
                owner.PendingGas.Count==1 && owner.PendingGas[0]==queued &&
                queued.Amount==amount && owner.GasAmountRef!=amount, "wrong receiver or missing step");
            CheckPayload(queued);
            Need(queued.Substeps==substeps, "changed transport subdivision");
            CheckCopy(queued.PortAbs,portAbs,true);
        }

        // Validate the queue before applying a scheduled gas result. Leave
        // drain authority with the subsequent local collection.
        internal DuctGasStep InspectQueued(DuctNetwork graph,DuctNetwork receiver)
        {
            lock(owner.GasLock)
            {
                CheckQueued(graph,receiver,true);
                return queued;
            }
        }

        internal void RequireQueued(DuctNetwork graph,DuctNetwork receiver,bool ready)
        {
            lock(owner.GasLock)
            {
                CheckQueued(graph,receiver,ready);
                phase=Phase.Collecting;
            }
        }

        // The ordinary gas mover installs this exact amount array before
        // moving species. Its caller must also return successfully. This
        // proves batch consumption, not payment of every outstanding debt.
        internal void Complete(DuctNetwork graph,DuctNetwork receiver)
        {
            lock(owner.GasLock)
            {
                Need(phase==Phase.Collecting && owner==graph && owner==receiver &&
                    owner.PendingGas.Count==0 && amount==owner.GasAmountRef, "missing drain receipt");
                phase=Phase.Complete;
            }
        }
    }
}
#endif
