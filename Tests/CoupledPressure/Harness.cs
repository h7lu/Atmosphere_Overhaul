// Test-only stand-ins. Five native source files are linked unchanged.
// Connectivity, duct affine evaluation, local sweeps and recording are synthetic;
// diagnostics and profiler are native. This is NOT execution of the full engine.
using System;
using System.Collections.Generic;
using System.Linq;
namespace UnityEngine { internal static class Mathf { internal static float Max(float a, float b) => Math.Max(a,b); } }
namespace AtmosphereOverhaul.Simulation
{
    internal sealed class LocalAtmosphereSettings
    {
        internal float CompressibleSolver = 1, CompressibleSorOmega = 1, CompressibleSorOmegaScale = 1;
        internal float TimeStep = .2f, PressureAccelerationScale = 2, CompressibleAdaptive, CompressibleSolveTolerance = .1f;
        internal int PressureIterations = 24, CompressibleMinSweeps = 3, CompressibleMaxSweeps = 120;
    }
    internal sealed class DuctNetwork
    {
        internal struct Grille { internal int Port; }
        internal int Width, Height;
        internal bool Prepared = true;
        internal Grille[] Grilles;
        internal int[] GrilleComponent, ComponentGrilleStart, ComponentGrilleCount, ComponentGrilles, ComponentYOffset;
        internal int ComponentCount => ComponentGrilleCount.Length;
        internal double[] Ys, Fs, F0, FRecorded;
        internal double PaPerUnit = 12, FPerQ = .101325;
        internal int NodeCount => Grilles.Length;
        internal bool Recorded;
        internal double[] PortEvalUnits, GrilleOpening;
        internal double[] FanSpeed = Array.Empty<double>();
        internal bool[] Open;
        internal Func<float[], double[]> OverrideFlow; // deliberate inconsistent-model fault injection only
        internal bool GrilleIsOpen(int g) => Open[g];
        internal void EvaluateFlows(float[] p, double[] output, object unused)
        {
            if (OverrideFlow != null) { Array.Copy(OverrideFlow(p), output, Grilles.Length); return; }
            Array.Copy(F0, output, Grilles.Length);
            for (int k = 0; k < ComponentCount; k++)
                for (int i = 0; i < ComponentGrilleCount[k]; i++)
                    for (int j = 0; j < ComponentGrilleCount[k]; j++)
                    {
                        int start = ComponentGrilleStart[k], row = ComponentGrilles[start+i], col = ComponentGrilles[start+j];
                        output[row] += Ys[ComponentYOffset[k]+i*ComponentGrilleCount[k]+j] * p[Grilles[col].Port];
                    }
        }
        internal static DuctNetwork Make(int w, int h, int[] ports, int[][] blocks, double[] ys)
        {
            int n = ports.Length, start = 0, off = 0;
            var d = new DuctNetwork { Width=w, Height=h, Grilles=ports.Select(c=>new Grille{Port=c}).ToArray(),
                Fs=new double[n], F0=new double[n], FRecorded=new double[n], Ys=ys,
                PortEvalUnits=new double[n], GrilleOpening=Enumerable.Repeat(1d,n).ToArray(),
                Open=Enumerable.Repeat(true,n).ToArray(), GrilleComponent=Enumerable.Repeat(-1,n).ToArray(),
                ComponentGrilles=blocks.SelectMany(b=>b).ToArray(), ComponentGrilleStart=new int[blocks.Length],
                ComponentGrilleCount=blocks.Select(b=>b.Length).ToArray(), ComponentYOffset=new int[blocks.Length] };
            for (int k=0;k<blocks.Length;k++) { d.ComponentGrilleStart[k]=start; d.ComponentYOffset[k]=off;
                foreach(int g in blocks[k]) d.GrilleComponent[g]=k; start+=blocks[k].Length; off+=blocks[k].Length*blocks[k].Length; }
            return d;
        }
    }
    public sealed partial class LocalAtmosphereEngine
    {
        private int Width=6, Height=5;
        private int Size => Width*Height;
        private float[] ObstacleMask, compAlpha, compBeta, compPn, compRhs, FaceOpenX, FaceOpenZ;
        private int[] airMoverComponents, airMoverComponentCells;
        private List<int> airMoverComponentStart, airMoverComponentCount;
        private List<bool> airMoverOpenComponents;
        private struct Pump { internal int Inlet, Outlet; internal int[] InletCells; }
        private List<Pump> nozzlePumps = new List<Pump>();
        private void EnsureAirMoverConnectivity() {} // fixture supplies topology
        private int AirMoverComponentOf(int c) => airMoverComponents[c];
        private bool ductLastWasCoarse;
        private DuctNetwork Ducts;
        private double[] ductEval;
        private void EnsureDuctScratch(int n) { if (ductEval == null || ductEval.Length<n) ductEval=new double[n]; }
        private readonly List<int> enclosureStart = new List<int>{0};
        private void EnsureEnclosures() {}
        private const int DeflationEvery = 8, ChokeEvery = 4;
        private bool CompressibleActive = true, DiagnoseCompressibleSolve;
        private double AmbientSurfacePressurePa = 101325;
        private sealed class Buffers { internal float[] Read, Write; internal void SwapReadWrite() { (Read,Write)=(Write,Read); } }
        private Buffers Pressure;
        private int LastSolveSweeps;
        private float[] sorRowDelta;
        private float[] EnsureSorOmegaMap(float s,float o,float scale,int it)=>new float[Size];
        // Deterministic test seam for the outer loop, not a numerical SOR/Jacobi implementation.
        private List<float[]> sweepInputs = new List<float[]>();
        private void CompressibleSorPass(float[] p,float[] a,float[] b,float[] pn,float[] rhs,float[] om,float[] delta,int color) { sweepInputs.Add((float[])rhs.Clone()); if(color==1) p[7]+=1; }
        private void CompressibleSweepPass(float[] read,float[] write,float[] a,float[] b,float[] pn,float[] rhs) { sweepInputs.Add((float[])rhs.Clone()); Array.Copy(read,write,Size); write[7]+=1; }
        private void SolveNozzlePressureEdges(float[] p,float[] om) {}
        private int records;
        private void DuctsEndSolve(float[] p)
        {
            if (!ductLastWasCoarse)
            {
                records++; Array.Copy(Ducts.Fs,Ducts.FRecorded,Ducts.Fs.Length);
                for (int g=0;g<Ducts.Grilles.Length;g++) Ducts.PortEvalUnits[g]=p[Ducts.Grilles[g].Port];
                Ducts.Recorded=true;
            }
        }
    }
}
