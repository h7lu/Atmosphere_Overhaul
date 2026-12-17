using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    // Maps duct grilles to solver ports for one preparation. No dispatch, graph
    // mutation, pressure storage or transport. The caller owns a preparation
    // lease and must validate it separately at every Native boundary.
    internal sealed class AffinePortLayout
    {
        internal readonly int FullCount;
        internal readonly int[] ActiveGrilles, Ports, Components;
        internal readonly double[,] Y;
        internal readonly double[] F0;
        internal readonly double PaPerUnit, FPerQ;
        private AffinePortLayout(int count, int[] active, int[] ports, int[] components,
            double[,] y, double[] f0, double paPerUnit, double fPerQ)
        {
            FullCount=count; ActiveGrilles=active; Ports=ports; Components=components;
            Y=y; F0=f0; PaPerUnit=paPerUnit; FPerQ=fPerQ;
        }
        private static void Need(bool ok,string reason)
        { if(!ok) throw new InvalidOperationException("AffinePortLayout: " + reason); }
        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        internal static void RequireResponseBudget(DuctPreparationIdentity.Response source)
        {
            Need(source!=null && source.PortCells!=null && (source.PortCells.Length>0 || source.AllowEmpty),"port bound");
            GuardedPortBlock.RequireFullPortBudget(source.PortCells.Length);
            Need(source.Order!=null && source.Y!=null,"response component shape");
            if (source.PortCells.Length==0)
                Need(source.Order.Length==0 && source.Y.Length==1 && source.Y[0]==0d,"invalid empty response sentinel");
            else GuardedPortBlock.RequirePackedResponseBudget(source.PortCells.Length,source.Order.Length,source.Y.Length);
        }

        // Native DuctNetwork stores component-local square blocks, including
        // closed connected grilles. Disconnected grilles are not in Order.
        // The constructor allocates a single zero Y sentinel for zero blocks.
        internal static AffinePortLayout Build(DuctPreparationIdentity.Response source,int gridSize)
        {
            RequireResponseBudget(source);
            Need(gridSize>0 && gridSize<=GuardedPortBlock.MaxCells,"grid bound");
            var s=source.Capture(); int n=s.PortCells.Length, nc=s.Counts.Length;
            var ids=new HashSet<int>(); var seen=new bool[n];
            var active=new List<int>(); var slots=new int[n];
            for(int g=0;g<n;g++)
            {
                slots[g]=-1;
                Need(ids.Add(s.PortIds[g]),"duplicate grille ID");
                Need(s.PortCells[g]>=0 && s.PortCells[g]<gridSize,"port cell index");
                Need(s.Components[g]>=-1 && s.Components[g]<nc,"component index");
                Need(!s.Open[g] || s.Components[g]>=0,"open disconnected grille");
                if(!s.Open[g]) Need(s.F0[g]==0d,"inactive affine offset");
            }
            int cursor=0,yCursor=0;
            for(int c=0;c<nc;c++)
            {
                int count=s.Counts[c];
                Need(count>=0 && count<=n-cursor && s.Starts[c]==cursor && s.Offsets[c]==yCursor,
                    "component packing");
                Need(count<=s.Order.Length-cursor && count*count<=s.Y.Length-yCursor,"component range");
                for(int i=0;i<count;i++)
                {
                    int g=s.Order[cursor+i];
                    Need(g>=0 && g<n && !seen[g] && s.Components[g]==c,"component membership");
                    seen[g]=true;
                    if(s.Open[g]) { slots[g]=active.Count; active.Add(g); }
                }
                for(int i=0;i<count;i++) for(int j=0;j<count;j++)
                {
                    int g=s.Order[cursor+i],h=s.Order[cursor+j];
                    if(!s.Open[g] || !s.Open[h]) Need(s.Y[yCursor+i*count+j]==0d,"inactive response row/column");
                }
                cursor+=count; yCursor+=count*count;
            }
            Need(cursor==s.Order.Length && s.Y.Length==Math.Max(1,yCursor),"trailing packed response");
            if(yCursor==0) Need(s.Y[0]==0d,"nonzero empty response sentinel");
            for(int g=0;g<n;g++) Need(seen[g]==(s.Components[g]>=0),"missing component membership");
            int m=active.Count;
            var ports=new int[m]; var components=new int[m]; var f0=new double[m]; var y=new double[m,m];
            for(int i=0;i<m;i++) { int g=active[i]; ports[i]=s.PortCells[g]; components[i]=s.Components[g]; f0[i]=s.F0[g]; }
            for(int c=0;c<nc;c++)
            {
                int count=s.Counts[c],first=s.Starts[c],off=s.Offsets[c];
                for(int i=0;i<count;i++) for(int j=0;j<count;j++)
                {
                    int a=slots[s.Order[first+i]],b=slots[s.Order[first+j]];
                    if(a>=0 && b>=0) y[a,b]=s.Y[off+i*count+j];
                }
            }
            return new AffinePortLayout(n,active.ToArray(),ports,components,y,f0,s.PaPerUnit,s.FPerQ);
        }

        internal double[] ProjectFlows(double[] full)
        {
            Need(full!=null && full.Length==FullCount,"full flow shape");
            var compact=new double[ActiveGrilles.Length]; var used=new bool[FullCount];
            for(int i=0;i<compact.Length;i++) { int g=ActiveGrilles[i]; used[g]=true; compact[i]=full[g]; }
            for(int g=0;g<full.Length;g++) Need(Finite(full[g]) && (used[g] || full[g]==0d),"invalid inactive/full flow");
            return compact;
        }
        internal double[] ExpandFlows(double[] compact)
        {
            Need(compact!=null && compact.Length==ActiveGrilles.Length,"compact flow shape");
            var full=new double[FullCount];
            for(int i=0;i<compact.Length;i++) { Need(Finite(compact[i]),"nonfinite compact flow"); full[ActiveGrilles[i]]=compact[i]; }
            return full;
        }
    }
}
