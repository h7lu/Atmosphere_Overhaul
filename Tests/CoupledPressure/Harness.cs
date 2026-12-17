// Test-only stand-ins. Two native source files are linked unchanged.
// Connectivity and the duct network are synthetic.
// This is NOT execution of the full engine.
using System;
using System.Collections.Generic;
using System.Linq;
namespace AtmosphereOverhaul.Simulation
{
    internal sealed class DuctNetwork
    {
        internal struct Grille { internal int Port; }
        internal int Width, Height;
        internal bool Prepared = true;
        internal Grille[] Grilles;
        internal int[] GrilleComponent, ComponentGrilleStart, ComponentGrilleCount, ComponentGrilles, ComponentYOffset;
        internal int ComponentCount => ComponentGrilleCount.Length;
        internal double[] Ys, Fs;
        internal bool[] Open;
        internal bool GrilleIsOpen(int g) => Open[g];
        internal static DuctNetwork Make(int w, int h, int[] ports, int[][] blocks, double[] ys)
        {
            int n = ports.Length, start = 0, off = 0;
            var d = new DuctNetwork { Width=w, Height=h, Grilles=ports.Select(c=>new Grille{Port=c}).ToArray(),
                Fs=new double[n], Ys=ys,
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
        // The fixture supplies topology.
        private void EnsureAirMoverConnectivity() {}
        private int AirMoverComponentOf(int c) => airMoverComponents[c];
        private DuctNetwork Ducts;
        private int[] aggregateOf, aggregateCells;
        private List<int> aggregateStart = new List<int>{0}, aggregateCount = new List<int>{0};
        private sealed class Buffers { internal float[] Read, Write; internal void SwapReadWrite() { (Read,Write)=(Write,Read); } }
        private Buffers Pressure;
    }
}
