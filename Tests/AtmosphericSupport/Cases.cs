using System;
using System.Linq;
using AtmosphereOverhaul.Simulation;

internal static class Cases
{
    private static int passed;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Assertion failed: " + label);
        passed++;
    }
    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidOperationException) { passed++; return; }
        throw new Exception("Malformed input accepted: " + label);
    }
    private sealed class Input
    {
        internal const int W = 7, H = 5, N = W*H;
        internal float[] Mask = new float[N], Roof = new float[N], Alpha = new float[N], Beta = new float[N],
            Pn = new float[N], Rhs = new float[N], P = new float[N], X = new float[N], Z = new float[N],
            RawX = new float[N], RawZ = new float[N], VentX = new float[N], VentZ = new float[N];
        internal int[] E = new int[N], A = new int[N], Basis = Enumerable.Repeat(-1,N).ToArray();
        // E1: 8,9,10, E2: 22,23. The stored ranges need not be sorted.
        internal int[] EC = { 9,8,10,23,22 }, ES = { 0,0,3 }, EN = { 0,3,2 };
        internal int[] AC = { 9,8,10,23,22 }, AS = { 0,0,2,3 }, AN = { 0,2,1,2 };
        internal int[] Ports = {22,22}, Nozzles = new int[0];
        internal Input()
        {
            foreach (int c in EC)
            {
                Mask[c] = Roof[c] = 1f; Alpha[c] = 0.125f;
                P[c] = c;
                E[c] = c < 20 ? 1 : 2; A[c] = c < 10 ? 1 : c == 10 ? 2 : 3;
            }
            X[8] = 1; X[9] = 0.5f; X[22] = 1;
            Array.Copy(X,RawX,N); Array.Copy(X,VentX,N);
            Basis[22] = Basis[23] = 0;
        }
        internal RestrictedAtmosphericSupport.Decision[] Run(RestrictedAtmosphericSupport.Scratch scratch = null)
            => RestrictedAtmosphericSupport.Classify(W,H,Mask,Roof,Alpha,Beta,Pn,Rhs,P,
                X,Z,RawX,RawZ,VentX,VentZ,E,EC,ES,EN,A,AC,AS,AN,Ports,Nozzles,Basis,scratch);
    }
    private static void Reason(Action<Input> mutate, string expected)
    {
        var t = new Input(); mutate(t);
        Check(t.Run()[0].Reason == expected, expected);
    }
    private static void Malformed(Action<Input> mutate, string label)
    {
        var t = new Input(); mutate(t); Reject(()=>t.Run(),label);
    }

    private static void DirtyReuse()
    {
        var scratch = new RestrictedAtmosphericSupport.Scratch(Input.N);
        var t = new Input();
        t.Basis = RestrictedAtmosphericSupport.Scratch.ResetBasis(Input.N, scratch);
        t.Basis[10] = 1;
        Check(t.Run(scratch)[0].Reason == "coupled_basis", "known basis member before reuse");
        t.Basis[10] = -2;
        Reject(() => t.Run(scratch), "invalid reused basis slot");
        var basis = RestrictedAtmosphericSupport.Scratch.ResetBasis(Input.N, scratch);
        Check(ReferenceEquals(t.Basis, basis) && basis.All(c => c == -1), "basis reset clears dirty ids");

        scratch.ClearSeen(Input.N).Fill(int.MaxValue);
        var first = t.Run(scratch)[0];
        Check(first.Eligible && first.Cells.SequenceEqual(new[] {8,9,10}) &&
              first.Aggregates[0].SequenceEqual(new[] {8,9}), "dirty partition scratch matches clean output");

        t.EC[1] = t.EC[0];
        Reject(() => t.Run(scratch), "duplicate enclosure during reuse");
        t.EC[1] = 8;
        t.A[11] = 2;
        Reject(() => t.Run(scratch), "omitted aggregate reverse-map cell during reuse");
        t.A[11] = 0;
        t.AC = new[] {10,8,9,22,23};
        t.AS = new[] {0,0,1,3};
        t.AN = new[] {0,1,2,2};
        t.A[8] = t.A[9] = 2;
        t.A[10] = 1;
        var changed = t.Run(scratch)[0];
        Check(changed.Eligible && changed.Aggregates[0].SequenceEqual(new[] {10}) &&
              first.Aggregates[0].SequenceEqual(new[] {8,9}), "changed ids after rejection and detached earlier result");

        Reject(() => t.Run(new RestrictedAtmosphericSupport.Scratch(Input.N - 1)), "wrong partition scratch size");
        Reject(() => RestrictedAtmosphericSupport.Scratch.ResetBasis(Input.N - 1, scratch), "wrong basis scratch size");
        t.Basis = new int[Input.N - 1];
        Reject(() => t.Run(scratch), "wrong input basis size during reuse");
    }

    private static void AllocationComparison()
    {
        const int side = 250, size = side * side, checks = 9;
        var zero = new float[size];
        var ids = new int[size];
        var empty = Array.Empty<int>();
        var sentinel = new[] {0};

        long Measure(bool reuse)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var scratch = reuse ? new RestrictedAtmosphericSupport.Scratch(size) : null;
            for (int i = 0; i < checks; i++)
            {
                var basis = RestrictedAtmosphericSupport.Scratch.ResetBasis(size, scratch);
                RestrictedAtmosphericSupport.Classify(side,side,zero,zero,zero,zero,zero,zero,zero,
                    zero,zero,zero,zero,zero,zero,ids,empty,sentinel,sentinel,ids,empty,sentinel,sentinel,
                    empty,empty,basis,scratch);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Measure(false);
        Measure(true);
        long baseline = Measure(false), reused = Measure(true);
        const long cellPayload = (3 * checks - 2) * size * sizeof(int);
        Check(baseline - reused >= cellPayload, "one solve removes 25 full-grid validation maps");
        Console.WriteLine($"Nine 250-square support checks allocated {baseline} bytes fresh and {reused} with solve-local scratch.");
    }

    private static void Main()
    {
        var t = new Input();
        var p = (float[])t.P.Clone(); var ec = (int[])t.EC.Clone(); var ac = (int[])t.AC.Clone();
        var a = t.Run();
        Check(a.Length==2 && a[0].Eligible && a[1].Reason=="grille","nominal and duct exclusion");
        Check(a[0].Cells.SequenceEqual(new[]{8,9,10}),"canonical full enclosure");
        Check(a[0].Aggregates.Length==2 && a[0].Aggregates[0].SequenceEqual(new[]{8,9}) &&
            a[0].Aggregates[1].SequenceEqual(new[]{10}),"complete actual aggregate lists");
        Check(t.P.SequenceEqual(p) && t.EC.SequenceEqual(ec) && t.AC.SequenceEqual(ac),"read-only input");
        a[0].Cells[0]=99; a[0].Aggregates[0][0]=99;
        Check(t.Run()[0].Cells[0]==8 && t.Run()[0].Aggregates[0][0]==8,"detached results");

        // Current operator, pre-vent and pre-choke edges are checked independently.
        Reason(x=>x.X[7]=0.1f,"crossing_face");
        Reason(x=>x.RawX[10]=0.1f,"crossing_face");
        Reason(x=>x.VentX[10]=0.1f,"crossing_face");
        Reason(x=>x.Z[1]=1f,"crossing_face"); // crossing to fixed map edge
        Reason(x=>x.X[9]=0f,"disconnected");
        Reason(x=>x.Roof[9]=0.5f,"not_interior_roofed_air");
        Reason(x=>x.Mask[8]=0f,"not_interior_roofed_air");
        Reason(x=>x.Alpha[9]=0.25f,"storage_or_sky");
        Reason(x=>x.Alpha[8]=float.NaN,"storage_or_sky");
        Reason(x=>x.Alpha[9]=0f,"storage_or_sky");
        Reason(x=>x.Beta[9]=1f,"storage_or_sky");
        Reason(x=>x.Pn[9]=float.NaN,"nonfinite_state");
        Reason(x=>x.Rhs[9]=float.PositiveInfinity,"nonfinite_state");
        Reason(x=>x.P[9]=float.NaN,"nonfinite_state");
        Reason(x=>x.X[8]=-0.1f,"invalid_face");
        Reason(x=>x.RawZ[8]=float.NaN,"invalid_face");
        Reason(x=>x.VentZ[8]=float.PositiveInfinity,"invalid_face");
        Reason(x=>{x.X[8]=float.MaxValue;x.X[9]=float.MaxValue;},"invalid_diagonal");
        Reason(x=>x.Ports=new[]{8,8},"grille"); // port presence, not opening or response
        Reason(x=>x.Nozzles=new[]{9,9},"nozzle_footprint"); // includes zero-rate footprint
        Reason(x=>x.Basis[10]=1,"coupled_basis");
        Malformed(x=>x.EC[1]=9,"duplicate enclosure cell");
        Malformed(x=>x.E[11]=1,"omitted reverse-map enclosure cell");
        Malformed(x=>x.A[8]=0,"aggregate missing");
        Malformed(x=>x.AC[0]=8,"duplicate aggregate cell");
        Malformed(x=>x.AN[1]=1,"partial aggregate range");
        Malformed(x=>x.ES[2]=4,"partition range gap");
        Malformed(x=>{x.AC[2]=22;x.AC[4]=10;x.A[22]=2;x.A[10]=3;},"aggregate crosses enclosures");
        Malformed(x=>x.Ports=new[]{-1},"invalid grille");
        Malformed(x=>x.Nozzles=new[]{Input.N},"invalid nozzle");
        Malformed(x=>x.Basis[8]=-2,"invalid basis slot");
        Malformed(x=>x.RawX=null,"missing physical faces");
        // Re-evaluate actual coefficients on every call even if membership is unchanged.
        t.X[10]=1f; Check(t.Run()[0].Reason=="crossing_face","open");
        t.X[10]=0f; Check(t.Run()[0].Eligible,"close");
        t.RawX[10]=1f; Check(t.Run()[0].Reason=="crossing_face","physical reopen");
        DirtyReuse();
        AllocationComparison();
        Console.WriteLine("PASS: " + passed + " source-linked atmospheric support assertions.");
    }
}
