using System;

namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {
        private static void RequireJet(bool ok, string why)
        { if (!ok) throw new InvalidOperationException("Nozzle jet: " + why); }
        private static bool IsFiniteNumber(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private void CapturePumpIdentity(DynamicStateCheckpoint immutable,DynamicStateCheckpoint pressureBefore,NozzlePump[] pumps)
        {
            foreach(var captured in pumps)
            {
                // Rate is the only mutable pump field owned by the transaction.
                var p=captured;
                immutable.ArraySlot(()=>p.InletCells);immutable.ArraySlot(()=>p.InletWeights);
                // Checkpoint scalars are immutable (restoration never called on this checkpoint).
                immutable.Scalar(()=>p.Inlet,v=>p.Inlet=v);immutable.Scalar(()=>p.Outlet,v=>p.Outlet=v);
                immutable.Scalar(()=>p.Requested,v=>p.Requested=v);immutable.Scalar(()=>p.Head,v=>p.Head=v);
                immutable.Scalar(()=>p.SweptPerPa,v=>p.SweptPerPa=v);
                immutable.Scalar(()=>p.PinInlet,v=>p.PinInlet=v);immutable.Scalar(()=>p.PinOutlet,v=>p.PinOutlet=v);
                immutable.Scalar(()=>p.PinInletPressure,v=>p.PinInletPressure=v);immutable.Scalar(()=>p.PinOutletPressure,v=>p.PinOutletPressure=v);
                pressureBefore.Scalar(()=>p.Rate,v=>p.Rate=v);
            }
        }
        private double JetRateLaw(NozzlePump p,double inlet,double outlet)
        {
            double q=Math.Max(0d,Math.Min(p.Requested,p.Requested-(p.Requested/(double)p.Head)*(outlet-inlet)));
            return Math.Min(q,p.SweptPerPa*Math.Max(0d,nozzleAmbientPa+inlet*nozzlePaPerUnit));
        }
        private float[] JetSourceRhs(float[] rhs,NozzlePump[] pumps,float[] rates)
        {
            var effective=(float[])rhs.Clone();
            for(int j=0;j<pumps.Length;j++)
            {
                var p=pumps[j];float q=rates[j];
                for(int i=0;i<p.InletCells.Length;i++)effective[p.InletCells[i]]-=q*p.InletWeights[i];
                effective[p.Outlet]+=q;
            }
            return effective;
        }
        // Local exact shared-inlet response with external neighbours held at the
        // current iterate. This is an update proposal, NOT a terminal solution.
        // Rate law is monotone in total extraction; the scalar bracket is bounded
        // by zero and sum(requests). No pressure writes, extra sweeps or global solve.
        private float[] ProposeJetRates(GuardedPortBlock.Input input,DuctPreparationIdentity.Response response,
            NozzlePump[] pumps,float[] p,float[] rhs)
        {
            var layout=AffinePortLayout.Build(response,Size);
            var local=new GuardedPortBlock.Input {Width=Width,Height=Height,Mask=ObstacleMask,Pressure=p,
                X=FaceOpenX,Z=FaceOpenZ,Alpha=input.Alpha,Beta=input.Beta,Pn=input.Pn,Rhs=rhs,
                Ports=layout.Ports,Y=layout.Y,F0=layout.F0,AdditionalBlockCells=input.AdditionalBlockCells};
            double free,resistance;
            GuardedPortBlock.SharedInletResponse(local,pumps[0].InletCells,pumps[0].InletWeights,out free,out resistance);
            double lo=0d,hi=0d;foreach(var pump in pumps)hi+=pump.Requested;
            for(int k=0;k<48;k++)
            {
                double mid=.5*(lo+hi), a=free-resistance*mid,total=0d;
                foreach(var pump in pumps)total+=JetRateLaw(pump,a,p[pump.Outlet]);
                if(total>mid)lo=mid;else hi=mid;
            }
            double inlet=free-resistance*.5*(lo+hi);
            var rates=new float[pumps.Length];
            for(int j=0;j<rates.Length;j++)
            {
                rates[j]=(float)JetRateLaw(pumps[j],inlet,p[pumps[j].Outlet]);
                RequireJet(IsFiniteNumber(rates[j]) && rates[j]>=0f && rates[j]<=pumps[j].Requested,"real jet proposed rate domain");
            }
            return rates;
        }
    }
}
