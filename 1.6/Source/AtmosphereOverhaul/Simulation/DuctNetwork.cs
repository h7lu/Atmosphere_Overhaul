using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
        public sealed partial class DuctNetwork
    {

        internal const double Area = 0.5;
        internal const double NodeVolume = 0.5;
        internal const double GrilleLoss = 1.5;
        internal const double GrilleLength = 0.5;
        internal const double FanBodyLoss = 1.0;
        internal const double FanHeadPa = 300;
        internal const double FanMaxFlow = 1.5;
        internal const double FanEfficiency = 0.4;
        internal const double FanIdleWatts = 10;
        internal const double FanSpinUpSeconds = 2;
        internal const double RamRecovery = 0.8;
        internal const double MinSpeed = 0.2;
        internal const double DischargeCoefficient = 0.42;
        internal const double Pstd = 101325, Tstd = 293.15, Rgas = 287.05, Gamma = 1.4, ChokeFactor = 0.5787;
        internal static readonly double RhoStd = Pstd / (Rgas * Tstd);
        internal const double CellVolume = 5;

        internal const double CowlArea = 0.5;
        internal const double CowlLoss = 2.0;
        internal const double CowlLength = 2.0;
        internal const double CowlStackHeight = 3.0;
        internal const double CowlSuction = 0.4;

        internal const double CowlExchangeBase = 0.075, CowlExchangeStack = 0.2, CowlExchangeWindPerMs = 0.005, CowlExchangeMax = 0.35;
        internal const int MaxSubsteps = 512;

        public struct GrilleSpec
        {
            public int Port;
            public int Duct;
            public int NormalX, NormalZ;
            public bool Floor;
            public bool Hidden;
            public int Id;
        }

        public struct FanSpec
        {
            public int Cell, DirX, DirZ, Id;
            public bool Hidden;
        }

                public struct SkySpec
        {
            public int Duct, Id;
            public bool Hidden;
        }

        public readonly int Width, Height;
        internal readonly int NodeCount;
        internal readonly int[] NodeCell;
        internal readonly byte[] NodeLayer;
        private readonly Dictionary<int, int> nodeOfCell;
        private readonly int[] neighbour;
        internal readonly int[] NodeKey;
        internal readonly int KeyCount;
        internal readonly int[] KeyNode;
        internal readonly int[] NodeChain, NodeChainIndex;

        internal int ChainCount;
        internal int[] ChainStart, ChainEnd;
        internal int[] ChainCellStart, ChainCellCount, ChainCells;
        internal double[] ChainLength;
        internal int[] ChainTurns;
        internal int[] ChainFanCount;
        private int[] chainFanStart, chainFanList;

        internal readonly GrilleSpec[] Grilles;
        internal readonly int[] GrilleKey;
        internal readonly FanSpec[] Fans;
        internal readonly int[] FanChain, FanSign;
        internal readonly SkySpec[] Skies;
        internal readonly int[] SkyKey;
        internal readonly int[] SkyGrille;
        internal bool SkyActive(int k) { return skyOpenNow[k]; }
        internal bool GrilleIsOpen(int g) { return grilleOpen[g]; }

        // Prepared command validation is independent of fan count. The map
        // owner still decides which graph/domain may enter the solver.
        internal bool PreparedFanCommandsValid(bool allowFan, bool allowDisconnected = false)
        {
            if (!Prepared || (allowFan ? Fans.Length == 0 || Skies.Length != 0 : Fans.Length != 0)) return false;
            for (int f = 0; f < Fans.Length; f++)
            {
                int chain = FanChain[f];
                float speed = FanSpeed[f];
                if ((chain != -1 || !allowDisconnected) && (uint)chain >= (uint)ChainCount ||
                    (FanSign[f] != 1 && FanSign[f] != -1) || !(speed >= 0f && speed <= 1f)) return false;
            }
            return true;
        }

        internal readonly int ComponentCount;
        internal readonly int[] KeyComponent;
        internal readonly int[] ComponentGrilleStart, ComponentGrilleCount, ComponentGrilles;
        internal readonly int[] GrilleComponent, GrilleSlot;
        internal readonly int[] ComponentYOffset;

                public readonly float[] GrilleOpening;
                public readonly float[] FanSpeed;
                public readonly float[] SkyOpen, SkyWindHeadPa;

        internal readonly double[] ChainQ, GrilleQ;
                internal readonly double[] SkyQ;
        private readonly double[] skyQPrev, skyThrottle, skyG, skyGLin, skyE, skyCap;
        private readonly bool[] skyOpenNow;
        private readonly double[] chainQPrev, grilleQPrev;

        private readonly double[] chainThrottle, grilleThrottle;
        internal readonly double[] NodeT, NodeVapor, NodeMist, NodeOxygen;
        internal readonly double[] NodePressureAbs;
        internal readonly double[] NodeAmount;

        private readonly double[] chainG, chainGLin, chainE, chainJ, chainCap, chainRho;
        private readonly double[] grilleG, grilleGLin, grilleE, grilleJ, grilleCap, grilleRho, grillePortAbs;
        private readonly bool[] grilleOpen;
        internal readonly double[] Ys;
        internal readonly double[] F0s, Fs, FRecorded, PortEvalUnits;
        internal double PaPerUnit = 1, FPerQ = 1;
        internal bool Prepared, Recorded;
        internal double LastDt = 1;

        private readonly int[] order, position;
        private readonly int[] lStart, lCount, lIdx;
        private readonly int[] opStart, opCount, opA, opB, opTarget;
        private readonly int[] chainSlot;
        private readonly double[] diag, lv, rhs, solveB;
        private readonly int[] unionParent;
        private readonly bool[] componentAnchored;

        public DuctReadout Readout { get; private set; }

        internal readonly Dictionary<string, double[]> GasConc = new Dictionary<string, double[]>();
        internal readonly Dictionary<string, double[]> GasTakeCarry = new Dictionary<string, double[]>();
        internal readonly Dictionary<string, double[]> GasGiveCarry = new Dictionary<string, double[]>();
        internal readonly List<DuctGasStep> PendingGas = new List<DuctGasStep>();
                internal double[] GasAmountRef;
        internal readonly object GasLock = new object();

        public bool HasGrilles { get { return Grilles.Length > 0; } }

                internal const byte LayerCommon = 0, LayerHidden = 1, LayerDevice = 2, LayerDeviceHidden = 3;
        internal static bool IsHiddenLayer(byte layer) { return layer == LayerHidden || layer == LayerDeviceHidden; }
        internal static bool IsDeviceLayer(byte layer) { return layer == LayerDevice || layer == LayerDeviceHidden; }

        public DuctNetwork(int width, int height, IList<int> ductCells, IList<GrilleSpec> grilles, IList<FanSpec> fans, IList<byte> layers = null,
            IList<SkySpec> skies = null)
        {
            Width = width; Height = height;
            nodeOfCell = new Dictionary<int, int>();
            var cells = new List<int>();
            var cellLayer = new List<byte>();

            var deviceKeys = new HashSet<int>();
            if (layers != null)
                for (int i = 0; i < ductCells.Count && i < layers.Count; i++)
                    if (IsDeviceLayer(layers[i])) deviceKeys.Add(CellNodeKey(ductCells[i], IsHiddenLayer(layers[i])));
            for (int i = 0; i < ductCells.Count; i++)
            {
                int c = ductCells[i];
                byte layer = layers != null && i < layers.Count ? layers[i] : LayerCommon;
                int cellKey = CellNodeKey(c, IsHiddenLayer(layer));
                if (!IsDeviceLayer(layer) && deviceKeys.Contains(cellKey)) continue;
                if (nodeOfCell.ContainsKey(cellKey)) continue;
                nodeOfCell[cellKey] = cells.Count; cells.Add(c); cellLayer.Add(layer);
            }
            NodeCount = cells.Count;
            NodeCell = cells.ToArray();
            NodeLayer = cellLayer.ToArray();
            neighbour = new int[NodeCount * 4];
            Func<int, bool, int> byKey = (cell, hidden) => LookupKey(cell, hidden);
            for (int n = 0; n < NodeCount; n++)
            {
                int c = NodeCell[n], x = c % width, z = c / width;
                byte layer = NodeLayer[n];
                neighbour[n * 4 + 0] = x + 1 < width ? PickJoined(c + 1, layer, byKey) : -1;
                neighbour[n * 4 + 1] = x > 0 ? PickJoined(c - 1, layer, byKey) : -1;
                neighbour[n * 4 + 2] = z + 1 < height ? PickJoined(c + width, layer, byKey) : -1;
                neighbour[n * 4 + 3] = z > 0 ? PickJoined(c - width, layer, byKey) : -1;
            }
            Grilles = new GrilleSpec[grilles.Count];
            for (int g = 0; g < Grilles.Length; g++) Grilles[g] = grilles[g];
            Fans = new FanSpec[fans.Count];
            for (int f = 0; f < Fans.Length; f++) Fans[f] = fans[f];
            Skies = new SkySpec[skies != null ? skies.Count : 0];
            for (int k = 0; k < Skies.Length; k++) Skies[k] = skies[k];

            bool[] isFan = new bool[NodeCount];
            int[] fanNode = new int[Fans.Length];
            var fanAt = new Dictionary<int, int>();
            for (int f = 0; f < Fans.Length; f++)
            {
                fanNode[f] = LookupKey(Fans[f].Cell, Fans[f].Hidden);
                if (fanNode[f] >= 0 && DirectionIndex(Fans[f].DirX, Fans[f].DirZ) >= 0) { isFan[fanNode[f]] = true; fanAt[fanNode[f]] = f; }
            }
            NodeKey = new int[NodeCount];
            for (int n = 0; n < NodeCount; n++) NodeKey[n] = -1;
            var keyNodes = new List<int>();
            var flood = new Stack<int>();
            for (int n = 0; n < NodeCount; n++)
            {
                if (isFan[n] || NodeKey[n] >= 0) continue;
                int section = keyNodes.Count;
                keyNodes.Add(n);
                NodeKey[n] = section; flood.Push(n);
                while (flood.Count > 0)
                {
                    int u = flood.Pop();
                    for (int d = 0; d < 4; d++)
                    {
                        int v = neighbour[u * 4 + d];
                        if (v >= 0 && !isFan[v] && NodeKey[v] < 0) { NodeKey[v] = section; flood.Push(v); }
                    }
                }
            }
            KeyCount = keyNodes.Count;
            KeyNode = keyNodes.ToArray();
            GrilleKey = new int[Grilles.Length];
            for (int g = 0; g < Grilles.Length; g++) { int node = LookupKey(Grilles[g].Duct, Grilles[g].Hidden); GrilleKey[g] = node >= 0 ? NodeKey[node] : -1; }
            SkyKey = new int[Skies.Length];
            for (int k = 0; k < Skies.Length; k++) { int node = LookupKey(Skies[k].Duct, Skies[k].Hidden); SkyKey[k] = node >= 0 ? NodeKey[node] : -1; }

            SkyGrille = new int[Skies.Length];
            for (int k = 0; k < Skies.Length; k++)
            {
                SkyGrille[k] = -1;
                for (int g = 0; g < Grilles.Length; g++)
                    if (Grilles[g].Floor && Grilles[g].Duct == Skies[k].Duct && Grilles[g].Port == Skies[k].Duct) { SkyGrille[k] = g; break; }
            }

            FanChain = new int[Fans.Length]; FanSign = new int[Fans.Length];
            for (int f = 0; f < Fans.Length; f++) { FanChain[f] = -1; FanSign[f] = 1; }
            var chainStartNode = new List<int>(); var chainEndNode = new List<int>();
            var chainCellList = new List<int>(); var chainCellStart = new List<int>(); var chainCellCount = new List<int>();
            var chainFanLines = new List<List<int>>();
            for (int f = 0; f < Fans.Length; f++)
            {
                int node = fanNode[f], d = DirectionIndex(Fans[f].DirX, Fans[f].DirZ);
                if (node < 0 || d < 0 || !isFan[node]) continue;
                int back = neighbour[node * 4 + Opposite(d)];
                int other;
                if (back >= 0 && isFan[back] && fanAt.TryGetValue(back, out other) && DirectionIndex(Fans[other].DirX, Fans[other].DirZ) == d) continue;
                var line = new List<int> { f };
                var lineNodes = new List<int> { node };
                int cur = node;
                while (true)
                {
                    int next = neighbour[cur * 4 + d];
                    if (next < 0 || !isFan[next]) break;
                    int nf = fanAt[next];
                    if (DirectionIndex(Fans[nf].DirX, Fans[nf].DirZ) != d) break;
                    line.Add(nf); lineNodes.Add(next); cur = next;
                }
                int front = neighbour[cur * 4 + d];
                if (back < 0 || front < 0 || isFan[back] || isFan[front]) continue;
                int chain = chainStartNode.Count;
                chainStartNode.Add(back); chainEndNode.Add(front);
                chainCellStart.Add(chainCellList.Count);
                chainCellList.Add(back); chainCellList.AddRange(lineNodes); chainCellList.Add(front);
                chainCellCount.Add(lineNodes.Count + 2);
                foreach (int lf in line) FanChain[lf] = chain;
                chainFanLines.Add(line);
            }
            ChainCount = chainStartNode.Count;
            ChainStart = new int[ChainCount]; ChainEnd = new int[ChainCount];
            for (int c = 0; c < ChainCount; c++) { ChainStart[c] = NodeKey[chainStartNode[c]]; ChainEnd[c] = NodeKey[chainEndNode[c]]; }
            ChainCells = chainCellList.ToArray();
            ChainCellStart = chainCellStart.ToArray(); ChainCellCount = chainCellCount.ToArray();
            ChainTurns = new int[ChainCount];
            ChainLength = new double[ChainCount];
            ChainFanCount = new int[ChainCount];
            for (int c = 0; c < ChainCount; c++) { ChainFanCount[c] = chainFanLines[c].Count; ChainLength[c] = chainFanLines[c].Count; }
            NodeChain = new int[NodeCount]; NodeChainIndex = new int[NodeCount];
            for (int n = 0; n < NodeCount; n++) NodeChain[n] = -1;
            for (int c = 0; c < ChainCount; c++)
                for (int j = 1; j + 1 < ChainCellCount[c]; j++)
                {
                    int node = ChainCells[ChainCellStart[c] + j];
                    NodeChain[node] = c; NodeChainIndex[node] = j;
                }
            chainFanStart = new int[ChainCount];
            for (int c = 1; c < ChainCount; c++) chainFanStart[c] = chainFanStart[c - 1] + ChainFanCount[c - 1];
            chainFanList = new int[Fans.Length];
            {
                int at = 0;
                for (int c = 0; c < ChainCount; c++) foreach (int lf in chainFanLines[c]) chainFanList[at++] = lf;
            }

            KeyComponent = new int[KeyCount];
            for (int k = 0; k < KeyCount; k++) KeyComponent[k] = -1;
            var adjacency = new List<int>[KeyCount];
            for (int k = 0; k < KeyCount; k++) adjacency[k] = new List<int>();
            for (int c = 0; c < ChainCount; c++)
                if (ChainStart[c] != ChainEnd[c]) { adjacency[ChainStart[c]].Add(ChainEnd[c]); adjacency[ChainEnd[c]].Add(ChainStart[c]); }
            int components = 0;
            var stack = new Stack<int>();
            for (int k = 0; k < KeyCount; k++)
            {
                if (KeyComponent[k] >= 0) continue;
                KeyComponent[k] = components; stack.Push(k);
                while (stack.Count > 0)
                {
                    int u = stack.Pop();
                    foreach (int v in adjacency[u]) if (KeyComponent[v] < 0) { KeyComponent[v] = components; stack.Push(v); }
                }
                components++;
            }
            ComponentCount = components;
            ComponentGrilleStart = new int[components]; ComponentGrilleCount = new int[components];
            GrilleComponent = new int[Grilles.Length]; GrilleSlot = new int[Grilles.Length];
            for (int g = 0; g < Grilles.Length; g++)
            {
                GrilleComponent[g] = GrilleKey[g] >= 0 ? KeyComponent[GrilleKey[g]] : -1;
                if (GrilleComponent[g] >= 0) ComponentGrilleCount[GrilleComponent[g]]++;
            }
            int cursor = 0;
            ComponentYOffset = new int[components];
            int yCursor = 0;
            for (int c = 0; c < components; c++)
            {
                ComponentGrilleStart[c] = cursor; cursor += ComponentGrilleCount[c];
                ComponentYOffset[c] = yCursor; yCursor += ComponentGrilleCount[c] * ComponentGrilleCount[c];
            }
            ComponentGrilles = new int[cursor];
            var fill = new int[components];
            for (int g = 0; g < Grilles.Length; g++)
            {
                int c = GrilleComponent[g];
                if (c < 0) continue;
                GrilleSlot[g] = fill[c];
                ComponentGrilles[ComponentGrilleStart[c] + fill[c]++] = g;
            }

            order = new int[KeyCount]; position = new int[KeyCount];
            var sets = new HashSet<int>[KeyCount];
            for (int k = 0; k < KeyCount; k++) { sets[k] = new HashSet<int>(adjacency[k]); sets[k].Remove(k); }
            bool[] gone = new bool[KeyCount];
            var later = new List<int>[KeyCount];
            for (int step = 0; step < KeyCount; step++)
            {
                int best = -1, bestDegree = int.MaxValue;
                for (int k = 0; k < KeyCount; k++)
                    if (!gone[k] && sets[k].Count < bestDegree) { best = k; bestDegree = sets[k].Count; }
                order[step] = best; position[best] = step; gone[best] = true;
                var nb = new List<int>(sets[best]);
                later[step] = nb;
                foreach (int u in nb)
                {
                    sets[u].Remove(best);
                    foreach (int w in nb) if (w != u) sets[u].Add(w);
                }
                sets[best].Clear();
            }
            lStart = new int[KeyCount]; lCount = new int[KeyCount];
            var lIdxList = new List<int>();
            var slotOf = new Dictionary<long, int>();
            for (int step = 0; step < KeyCount; step++)
            {
                lStart[step] = lIdxList.Count;
                foreach (int u in later[step]) { slotOf[Pair(order[step], u)] = lIdxList.Count; lIdxList.Add(u); }
                lCount[step] = later[step].Count;
            }
            lIdx = lIdxList.ToArray();
            opStart = new int[KeyCount]; opCount = new int[KeyCount];
            var oa = new List<int>(); var ob = new List<int>(); var ot = new List<int>();
            for (int step = 0; step < KeyCount; step++)
            {
                opStart[step] = oa.Count;
                for (int a = 0; a < lCount[step]; a++)
                    for (int b = a; b < lCount[step]; b++)
                    {
                        int ja = lStart[step] + a, jb = lStart[step] + b;
                        int u = lIdx[ja], w = lIdx[jb];
                        int target;
                        if (u == w) target = -1 - u;
                        else
                        {
                            int first = position[u] < position[w] ? u : w, second = first == u ? w : u;
                            target = slotOf[Pair(first, second)];
                        }
                        oa.Add(ja); ob.Add(jb); ot.Add(target);
                    }
                opCount[step] = oa.Count - opStart[step];
            }
            opA = oa.ToArray(); opB = ob.ToArray(); opTarget = ot.ToArray();
            chainSlot = new int[ChainCount];
            for (int c = 0; c < ChainCount; c++)
            {
                int a = ChainStart[c], b = ChainEnd[c];
                if (a == b) { chainSlot[c] = -1; continue; }
                int first = position[a] < position[b] ? a : b, second = first == a ? b : a;
                chainSlot[c] = slotOf[Pair(first, second)];
            }

            int m = Grilles.Length;
            GrilleOpening = new float[m]; for (int g = 0; g < m; g++) GrilleOpening[g] = 1f;
            FanSpeed = new float[Fans.Length];
            int sk = Skies.Length;
            SkyOpen = new float[sk]; SkyWindHeadPa = new float[sk];
            SkyQ = new double[sk]; skyQPrev = new double[sk]; skyThrottle = new double[sk]; skyG = new double[sk];
            skyGLin = new double[sk]; skyE = new double[sk]; skyCap = new double[sk]; skyOpenNow = new bool[sk];
            for (int k = 0; k < sk; k++) { SkyOpen[k] = 1f; skyThrottle[k] = 1; }
            ChainQ = new double[ChainCount]; GrilleQ = new double[m];
            chainQPrev = new double[ChainCount]; grilleQPrev = new double[m];
            chainThrottle = new double[ChainCount]; grilleThrottle = new double[m];
            for (int c = 0; c < ChainCount; c++) chainThrottle[c] = 1;
            for (int g = 0; g < m; g++) grilleThrottle[g] = 1;
            NodeT = new double[NodeCount]; NodeVapor = new double[NodeCount]; NodeMist = new double[NodeCount]; NodeOxygen = new double[NodeCount];
            NodePressureAbs = new double[NodeCount]; NodeAmount = new double[NodeCount];
            for (int n = 0; n < NodeCount; n++) { NodeT[n] = 20; NodeOxygen[n] = 21; NodePressureAbs[n] = Pstd; NodeAmount[n] = NodeVolume; }
            chainG = new double[ChainCount]; chainGLin = new double[ChainCount]; chainE = new double[ChainCount];
            chainJ = new double[ChainCount]; chainCap = new double[ChainCount]; chainRho = new double[ChainCount];
            grilleG = new double[m]; grilleGLin = new double[m]; grilleE = new double[m]; grilleJ = new double[m];
            grilleCap = new double[m]; grilleRho = new double[m]; grillePortAbs = new double[m]; grilleOpen = new bool[m];
            Ys = new double[Math.Max(1, yCursor)];
            F0s = new double[m]; Fs = new double[m]; FRecorded = new double[m]; PortEvalUnits = new double[m];
            diag = new double[KeyCount]; lv = new double[lIdx.Length]; rhs = new double[KeyCount]; solveB = new double[KeyCount];
            unionParent = new int[KeyCount];
            componentAnchored = new bool[KeyCount];
            fanDp = new double[Fans.Length]; fanQv = new double[Fans.Length]; fanWatts = new double[Fans.Length]; fanSigma = new double[Fans.Length];
        }

        internal static int CellNodeKey(int cell, bool hidden) { return cell * 2 + (hidden ? 1 : 0); }
        private int LookupKey(int cell, bool hidden) { int n; return nodeOfCell.TryGetValue(CellNodeKey(cell, hidden), out n) ? n : -1; }
                private int Lookup(int cell) { int n = LookupKey(cell, false); return n >= 0 ? n : LookupKey(cell, true); }

                internal static int PickJoined(int neighbourCell, byte layer, Func<int, bool, int> lookupKey)
        {
            return lookupKey(neighbourCell, IsHiddenLayer(layer));
        }
                internal int NodeOf(int cell, bool hidden) { return LookupKey(cell, hidden); }
        internal int NodeOf(int cell) { return Lookup(cell); }
        private static int Opposite(int d) { return d ^ 1; }
        private static long Pair(int a, int b) { return ((long)a << 32) | (uint)b; }

        private static int DirectionIndex(int dx, int dz)
        {
            if (dx > 0) return 0; if (dx < 0) return 1; if (dz > 0) return 2; if (dz < 0) return 3; return -1;
        }

                internal void PrepareStep(float[] stored, float ambient, float[] temperature, float[] vx, float[] vz, float[] obstacle,
            double dt, double paPerUnit, double fPerQ, float ambientCelsius = 20f)
        {
            Prepared = false; Recorded = false;
            LastDt = dt = Math.Max(1e-4, dt);
            PaPerUnit = paPerUnit; FPerQ = fPerQ;
            int size = Width * Height;

            for (int g = 0; g < Grilles.Length; g++)
            {
                GrilleSpec s = Grilles[g];
                int port = s.Port;
                bool open = GrilleKey[g] >= 0 && (uint)port < (uint)size && obstacle[port] > 0f && !OnBorder(port)
                    && GrilleOpening[g] > 0.001f;
                grilleOpen[g] = open;
                grilleG[g] = grilleGLin[g] = grilleE[g] = grilleJ[g] = 0;
                if (!open) { GrilleQ[g] = 0; grilleThrottle[g] = 1; continue; }
                double pAbs = Math.Max(0, ambient + (stored != null ? stored[port] : 0f));
                double tK = Math.Max(20, temperature[port] + 273.15);
                double rho = Math.Max(0.005, pAbs / (Rgas * tK));
                grillePortAbs[g] = pAbs; grilleRho[g] = rho;
                double d = GrilleOpening[g];
                double k = GrilleLoss / (d * d) * RhoStd * RhoStd / (2 * rho * Area * Area);
                double inertia = RhoStd * GrilleLength / Area / dt;
                double q0 = GrilleQ[g];
                double a0 = Math.Max(0.5 * (Math.Abs(q0) + Math.Abs(grilleQPrev[g])), MinSpeed * Area * rho / RhoStd);
                double z = inertia + k * a0;
                double e = inertia * q0;
                if (!s.Floor)
                {
                    double un = vx[port] * s.NormalX + vz[port] * s.NormalZ;
                    e += RamRecovery * rho * 0.5 * un * Math.Abs(un);
                }
                grilleGLin[g] = 1 / z; grilleE[g] = e;
                grilleCap[g] = ChokeCap(Math.Max(pAbs, NodePressureAbs[KeyNode[GrilleKey[g]]]), tK, Area);
                grilleG[g] = grilleGLin[g] * grilleThrottle[g];
            }

            double tOut = Math.Max(20, ambientCelsius + 273.15);
            double rhoOut = Math.Max(0.005, ambient / (Rgas * tOut));
            for (int k = 0; k < Skies.Length; k++)
            {
                bool open = SkyKey[k] >= 0 && SkyOpen[k] > 0.5f && ambient > 0;
                skyOpenNow[k] = open;
                skyG[k] = skyGLin[k] = skyE[k] = 0;
                if (!open) { SkyQ[k] = 0; skyThrottle[k] = 1; continue; }
                int node = KeyNode[SkyKey[k]];
                double tIn = Math.Max(20, NodeT[node] + 273.15);
                double kLoss = CowlLoss * RhoStd * RhoStd / (2 * rhoOut * CowlArea * CowlArea);
                double inertia = RhoStd * CowlLength / CowlArea / dt;
                double q0 = SkyQ[k];
                double a0 = Math.Max(0.5 * (Math.Abs(q0) + Math.Abs(skyQPrev[k])), MinSpeed * CowlArea * rhoOut / RhoStd);
                double head = SkyWindHeadPa[k] + rhoOut * 9.81 * CowlStackHeight * (1 - tOut / tIn);
                skyGLin[k] = 1 / (inertia + kLoss * a0);
                skyE[k] = inertia * q0 - head;
                skyCap[k] = ChokeCap(Math.Max(ambient, NodePressureAbs[node]), q0 >= 0 ? tOut : tIn, CowlArea);
                skyG[k] = skyGLin[k] * skyThrottle[k];
            }

            double spin = 1 - Math.Exp(-dt / FanSpinUpSeconds);
            for (int f = 0; f < Fans.Length; f++)
            {
                double target = Math.Max(0, Math.Min(1, FanSpeed[f]));
                fanSigma[f] += (target - fanSigma[f]) * spin;
                if (fanSigma[f] < 1e-4 && target == 0) fanSigma[f] = 0;
            }

            for (int c = 0; c < ChainCount; c++)
            {
                int ns = KeyNode[ChainStart[c]], ne = KeyNode[ChainEnd[c]];
                double pMean = 0.5 * (NodePressureAbs[ns] + NodePressureAbs[ne]);
                double tMean = 0.5 * (NodeT[ns] + NodeT[ne]) + 273.15;
                double rho = Math.Max(0.005, pMean / (Rgas * Math.Max(20, tMean)));
                chainRho[c] = rho;
                double kSum = FanBodyLoss * ChainFanCount[c];
                double k = kSum * RhoStd * RhoStd / (2 * rho * Area * Area);
                double inertia = RhoStd * ChainLength[c] / Area / dt;
                double q0 = ChainQ[c];
                double a0 = Math.Max(0.5 * (Math.Abs(q0) + Math.Abs(chainQPrev[c])), MinSpeed * Area * rho / RhoStd);
                double z = inertia + k * a0;
                double e = inertia * q0;
                chainE[c] = e; chainGLin[c] = 0;
                for (int fi = chainFanStart[c]; fi < chainFanStart[c] + ChainFanCount[c]; fi++)
                {
                    int f = chainFanList[fi];
                    double sigma = fanSigma[f];
                    if (sigma <= 0) continue;
                    double qv = FanSign[f] * q0 * RhoStd / rho;
                    if (qv >= FanMaxFlow * sigma) continue;
                    z += FanHeadPa * sigma / FanMaxFlow * RhoStd / rho;
                    chainE[c] += FanSign[f] * FanHeadPa * sigma * sigma;
                }
                chainGLin[c] = 1 / z;
                double up = q0 >= 0 ? NodePressureAbs[ns] : NodePressureAbs[ne];
                double tUp = (q0 >= 0 ? NodeT[ns] : NodeT[ne]) + 273.15;
                chainCap[c] = ChokeCap(up, tUp, Area);
                chainJ[c] = 0;
                chainG[c] = chainGLin[c] * chainThrottle[c];
            }
            Assemble();
            if (!Factorise()) return;
            if (PredictThrottles(stored, size))
            {
                Assemble();
                if (!Factorise()) return;
            }

            double unit = paPerUnit * fPerQ;
            for (int comp = 0; comp < ComponentCount; comp++)
            {
                int m = ComponentGrilleCount[comp], first = ComponentGrilleStart[comp], off = ComponentYOffset[comp];
                for (int i = 0; i < m * m; i++) Ys[off + i] = 0;
                for (int b = 0; b < m; b++)
                {
                    int h = ComponentGrilles[first + b];
                    if (!grilleOpen[h] || grilleG[h] <= 0) continue;
                    Array.Clear(solveB, 0, KeyCount);
                    solveB[GrilleKey[h]] = grilleG[h];
                    Solve(solveB);
                    for (int a = 0; a < m; a++)
                    {
                        int g = ComponentGrilles[first + a];
                        if (!grilleOpen[g] || grilleG[g] <= 0) continue;
                        double y = grilleG[g] * ((g == h ? 1 : 0) - solveB[GrilleKey[g]]);
                        Ys[off + a * m + b] = y * unit;
                    }
                }
            }
            Array.Copy(rhs, solveB, KeyCount);
            Solve(solveB);
            for (int g = 0; g < Grilles.Length; g++)
            {
                if (!grilleOpen[g]) { F0s[g] = 0; continue; }
                double q0 = grilleG[g] > 0 ? grilleG[g] * (grilleE[g] - solveB[GrilleKey[g]]) : grilleJ[g];
                F0s[g] = q0 * fPerQ;
            }
            Prepared = true;
        }

        private bool OnBorder(int cell)
        {
            int x = cell % Width, z = cell / Width;
            return x == 0 || z == 0 || x == Width - 1 || z == Height - 1;
        }

                internal double[] GrilleRoomResistance;

                private bool PredictThrottles(float[] stored, int size)
        {
            bool rooms = GrilleRoomResistance != null && GrilleRoomResistance.Length == Grilles.Length;
            if (rooms)
            {
                for (int g = 0; g < Grilles.Length; g++)
                    if (grilleOpen[g] && grilleG[g] > 0 && GrilleRoomResistance[g] > 0)
                        grilleG[g] = 1 / (1 / grilleG[g] + GrilleRoomResistance[g]);
                Assemble();
                if (!Factorise()) { RestoreGrilleConductance(); return true; }
            }
            Array.Copy(rhs, solveB, KeyCount);
            for (int g = 0; g < Grilles.Length; g++)
            {
                if (!grilleOpen[g] || grilleG[g] <= 0) continue;
                int port = Grilles[g].Port;
                double p = stored != null && (uint)port < (uint)size ? stored[port] : 0;
                solveB[GrilleKey[g]] += grilleG[g] * p;
                PortEvalUnits[g] = p;
            }
            Solve(solveB);
            bool changed = false;
            for (int g = 0; g < Grilles.Length; g++)
            {
                if (!grilleOpen[g] || grilleG[g] <= 0) continue;
                double q = grilleG[g] * (PortEvalUnits[g] - solveB[GrilleKey[g]] + grilleE[g]);
                if (Math.Abs(q) <= grilleCap[g]) continue;
                double t = Math.Max(1e-4, grilleThrottle[g] * grilleCap[g] / Math.Abs(q));
                if (t < grilleThrottle[g]) { grilleThrottle[g] = t; changed = true; }
            }
            for (int k = 0; k < Skies.Length; k++)
            {
                if (!skyOpenNow[k] || skyG[k] <= 0) continue;
                double q = skyG[k] * (skyE[k] - solveB[SkyKey[k]]);
                if (Math.Abs(q) <= skyCap[k]) continue;
                double t = Math.Max(1e-4, skyThrottle[k] * skyCap[k] / Math.Abs(q));
                if (t < skyThrottle[k]) { skyThrottle[k] = t; skyG[k] = skyGLin[k] * t; changed = true; }
            }
            for (int c = 0; c < ChainCount; c++)
            {
                int a = ChainStart[c], b = ChainEnd[c];
                double q = chainG[c] * ((a == b ? 0 : solveB[a] - solveB[b]) + chainE[c]);
                if (Math.Abs(q) <= chainCap[c]) continue;
                double t = Math.Max(1e-4, chainThrottle[c] * chainCap[c] / Math.Abs(q));
                if (t < chainThrottle[c]) { chainThrottle[c] = t; chainG[c] = chainGLin[c] * t; changed = true; }
            }
            if (rooms) RestoreGrilleConductance();
            return changed || rooms;
        }

        private void RestoreGrilleConductance()
        {
            for (int g = 0; g < Grilles.Length; g++) grilleG[g] = grilleOpen[g] ? grilleGLin[g] * grilleThrottle[g] : 0;
        }

        private static double NextThrottle(double old, double free, double cap)
        {
            double f = Math.Abs(free);
            double next = f <= cap ? 1 : cap / f;
            return Math.Max(1e-4, Math.Min(1, Math.Min(next, old * 2)));
        }

        private static double ChokeCap(double pUpAbs, double kelvin, double area)
        {
            if (pUpAbs <= 0) return 0;
            double g = pUpAbs * Math.Sqrt(Gamma / (Rgas * Math.Max(20, kelvin))) * ChokeFactor;
            return DischargeCoefficient * g * area / RhoStd;
        }

                private void Assemble()
        {
            Array.Clear(diag, 0, KeyCount);
            Array.Clear(lv, 0, lv.Length);
            Array.Clear(rhs, 0, KeyCount);
            for (int k = 0; k < KeyCount; k++) { unionParent[k] = k; componentAnchored[k] = false; }
            for (int c = 0; c < ChainCount; c++)
            {
                int a = ChainStart[c], b = ChainEnd[c];
                if (a == b) continue;
                double g = chainG[c];
                if (g > 0)
                {
                    diag[a] += g; diag[b] += g; lv[chainSlot[c]] -= g;
                    rhs[a] -= g * chainE[c]; rhs[b] += g * chainE[c];
                    Union(a, b);
                }
                else { rhs[a] -= chainJ[c]; rhs[b] += chainJ[c]; }
            }
            for (int g = 0; g < Grilles.Length; g++)
            {
                if (!grilleOpen[g]) continue;
                int k = GrilleKey[g];
                if (grilleG[g] > 0) { diag[k] += grilleG[g]; rhs[k] += grilleG[g] * grilleE[g]; }
                else rhs[k] += grilleJ[g];
            }
            for (int k = 0; k < Skies.Length; k++)
            {
                if (!skyOpenNow[k] || skyG[k] <= 0) continue;
                diag[SkyKey[k]] += skyG[k]; rhs[SkyKey[k]] += skyG[k] * skyE[k];
            }
            for (int k = 0; k < Skies.Length; k++)
                if (skyOpenNow[k] && skyG[k] > 0) componentAnchored[Find(SkyKey[k])] = true;
            for (int g = 0; g < Grilles.Length; g++)
                if (grilleOpen[g] && grilleG[g] > 0) componentAnchored[Find(GrilleKey[g])] = true;
            for (int k = 0; k < KeyCount; k++)
            {
                int root = Find(k);
                if (!componentAnchored[root]) { diag[k] += 1.0; componentAnchored[root] = true; }
            }
        }

        private int Find(int k) { while (unionParent[k] != k) { unionParent[k] = unionParent[unionParent[k]]; k = unionParent[k]; } return k; }
        private void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) unionParent[a] = b; }

        private bool Factorise()
        {
            for (int step = 0; step < KeyCount; step++)
            {
                int v = order[step];
                double d = diag[v];
                if (!(d > 1e-300)) { d = 1e-300; diag[v] = d; }
                int s0 = lStart[step], s1 = s0 + lCount[step];
                for (int j = s0; j < s1; j++) lv[j] /= d;
                int o0 = opStart[step], o1 = o0 + opCount[step];
                for (int o = o0; o < o1; o++)
                {
                    double update = lv[opA[o]] * lv[opB[o]] * d;
                    int t = opTarget[o];
                    if (t < 0) diag[-1 - t] -= update; else lv[t] -= update;
                }
            }
            for (int k = 0; k < KeyCount; k++) if (double.IsNaN(diag[k]) || double.IsInfinity(diag[k])) return false;
            return true;
        }

        private void Solve(double[] b)
        {
            for (int step = 0; step < KeyCount; step++)
            {
                int v = order[step]; double bv = b[v];
                if (bv == 0) continue;
                int s0 = lStart[step], s1 = s0 + lCount[step];
                for (int j = s0; j < s1; j++) b[lIdx[j]] -= lv[j] * bv;
            }
            for (int k = 0; k < KeyCount; k++) b[k] /= diag[k];
            for (int step = KeyCount - 1; step >= 0; step--)
            {
                int v = order[step]; double sum = b[v];
                int s0 = lStart[step], s1 = s0 + lCount[step];
                for (int j = s0; j < s1; j++) sum -= lv[j] * b[lIdx[j]];
                b[v] = sum;
            }
        }

#if RW17
        internal void EvaluateFlows(float[] p, double[] outFlows, double[] portShift)
            => EvaluateFlowsCore(p, outFlows, portShift, pressureByGrille: false);

        internal void EvaluateFlowsAtPortUnits(float[] portUnits, double[] outFlows)
        {
            if (portUnits == null || portUnits.Length != Grilles.Length)
                throw new ArgumentException("Expected one pressure value per grille.", nameof(portUnits));
            EvaluateFlowsCore(portUnits, outFlows, null, pressureByGrille: true);
        }

        private void EvaluateFlowsCore(float[] pressure, double[] outFlows, double[] portShift, bool pressureByGrille)
#else
        internal void EvaluateFlows(float[] p, double[] outFlows, double[] portShift)
#endif
        {
            for (int comp = 0; comp < ComponentCount; comp++)
            {
                int m = ComponentGrilleCount[comp], first = ComponentGrilleStart[comp], off = ComponentYOffset[comp];
                for (int a = 0; a < m; a++)
                {
                    int g = ComponentGrilles[first + a];
                    double sum = F0s[g];
                    int row = off + a * m;
                    for (int b = 0; b < m; b++)
                    {
                        double y = Ys[row + b];
                        if (y == 0) continue;
                        int h = ComponentGrilles[first + b];
#if RW17
                        double pv = pressure[pressureByGrille ? h : Grilles[h].Port];
#else
                        double pv = p[Grilles[h].Port];
#endif
                        if (portShift != null) pv += portShift[h];
                        sum += y * pv;
                    }
                    outFlows[g] = sum;
                }
            }
            for (int g = 0; g < Grilles.Length; g++) if (GrilleComponent[g] < 0) outFlows[g] = 0;
        }

                internal void Record(double[] flows, double[] portUnits)
        {
            Array.Copy(flows, FRecorded, FRecorded.Length);
            Array.Copy(portUnits, PortEvalUnits, PortEvalUnits.Length);
            Recorded = true;
        }

        private readonly double[] fanDp, fanQv, fanWatts, fanSigma;
        // Keep the physical component IDs and zero-width response blocks.
        // Only a stopped owner may disregard components made of plain pipes.
        internal int StoppedComponentCount
        {
            get
            {
                if (ComponentCount == 1) return 1;
                if (Grilles.Length != 4 || Fans.Length != 1 || Skies.Length != 0 ||
                    Fans[0].Hidden || Fans[0].Id <= 0 || FanChain[0] < 0 || FanSpeed[0] != 0 || HasFanMomentum)
                    return 0;
                int fan = KeyComponent[ChainStart[FanChain[0]]];
                int active = 0;
                for (int c = 0; c < ComponentCount; c++)
                {
                    int ports = ComponentGrilleCount[c];
                    if (ports == 0) continue;
                    if (ports != 2 && ports != 4) return 0;
                    active++;
                }
                if (ComponentGrilleCount[fan] == 0) return 0;
                for (int g = 0; g < Grilles.Length; g++)
                {
                    var port = Grilles[g];
                    if (port.Id <= 0 || port.Id == Fans[0].Id || !port.Floor || port.Hidden ||
                        GrilleOpening[g] != 1f || GrilleKey[g] < 0 || GrilleComponent[g] < 0)
                        return 0;
                    for (int i = 0; i < g; i++)
                        if (Grilles[i].Id == port.Id || Grilles[i].Port == port.Port) return 0;
                }
                if (active < ComponentCount)
                    for (int n = 0; n < NodeCount; n++)
                        if (NodeKey[n] >= 0 && ComponentGrilleCount[KeyComponent[NodeKey[n]]] == 0 &&
                            NodeLayer[n] != LayerCommon) return 0;
                return active;
            }
        }

        internal bool IsStoppedSplit => StoppedComponentCount == 2;

#if RW17
        private bool[] retainedPipeComponents;
        internal void RetainDetachedPipes(bool general = false)
        {
            if (!general && StoppedComponentCount == 0)
                throw new InvalidOperationException("Unsupported stopped duct layout.");
            var retained = new bool[ComponentCount];
            for (int c = 0; c < ComponentCount; c++) retained[c] = ComponentGrilleCount[c] == 0;
            // A portless powered loop is not a plain-pipe island. Preserve
            // only components with no devices, including device-layer nodes.
            for (int c = 0; c < ChainCount; c++) retained[KeyComponent[ChainStart[c]]] = false;
            for (int n = 0; n < NodeCount; n++)
                if (NodeKey[n] >= 0 && NodeLayer[n] != LayerCommon)
                    retained[KeyComponent[NodeKey[n]]] = false;
            retainedPipeComponents = retained;
        }

        private bool DetachedPipeKey(int key) =>
            retainedPipeComponents != null && retainedPipeComponents[KeyComponent[key]];
#endif

        internal bool HasFanMomentum
        {
            get { foreach(double spin in fanSigma) if(spin!=0d)return true; return false; }
        }
        internal double FanSpin(int index) { return fanSigma[index]; }

                internal void FinishStep(float ambient)
        {
            if (!Prepared || !Recorded) { Prepared = false; return; }
            Array.Copy(rhs, solveB, KeyCount);
            for (int g = 0; g < Grilles.Length; g++)
                if (grilleOpen[g] && grilleG[g] > 0) solveB[GrilleKey[g]] += grilleG[g] * PortEvalUnits[g] * PaPerUnit;
            Solve(solveB);
            Array.Copy(ChainQ, chainQPrev, ChainCount);
            Array.Copy(GrilleQ, grilleQPrev, GrilleQ.Length);
            for (int g = 0; g < Grilles.Length; g++)
            {
                if (!grilleOpen[g]) { GrilleQ[g] = 0; continue; }
                double q = FRecorded[g] / FPerQ;
                GrilleQ[g] = q;
                double free = grilleGLin[g] * (PortEvalUnits[g] * PaPerUnit - solveB[GrilleKey[g]] + grilleE[g]);
                grilleThrottle[g] = NextThrottle(grilleThrottle[g], free, grilleCap[g]);
            }
            Array.Copy(SkyQ, skyQPrev, SkyQ.Length);
            for (int k = 0; k < Skies.Length; k++)
            {
                if (!skyOpenNow[k]) { SkyQ[k] = 0; continue; }
                double free = skyGLin[k] * (skyE[k] - solveB[SkyKey[k]]);
                SkyQ[k] = skyG[k] * (skyE[k] - solveB[SkyKey[k]]);
                skyThrottle[k] = NextThrottle(skyThrottle[k], free, skyCap[k]);
            }
            for (int c = 0; c < ChainCount; c++)
            {
                int a = ChainStart[c], b = ChainEnd[c];
                double dx = solveB[a] - solveB[b];
                double free = chainGLin[c] * (dx + chainE[c]);
                ChainQ[c] = chainG[c] * ((a == b ? 0 : dx) + chainE[c]);
                chainThrottle[c] = NextThrottle(chainThrottle[c], a == b ? chainGLin[c] * chainE[c] : free, chainCap[c]);
            }

            for (int n = 0; n < NodeCount; n++)
            {
                int key = NodeKey[n];
                if (key < 0) continue;
#if RW17
                // The numerical anchor has no physical reservoir behind it.
                if (DetachedPipeKey(key)) continue;
#endif
                NodePressureAbs[n] = Math.Max(0, ambient + solveB[key]);
            }
            for (int c = 0; c < ChainCount; c++)
            {
                int count = ChainCellCount[c];
                double pa = NodePressureAbs[KeyNode[ChainStart[c]]], pb = NodePressureAbs[KeyNode[ChainEnd[c]]];
                for (int j = 1; j < count - 1; j++)
                {
                    double t = j / (double)(count - 1);
                    NodePressureAbs[ChainCells[ChainCellStart[c] + j]] = pa + (pb - pa) * t;
                }
            }

            for (int f = 0; f < Fans.Length; f++)
            {
                fanDp[f] = fanQv[f] = 0; fanWatts[f] = 0;
                int c = FanChain[f];
                double sigma = fanSigma[f];
                if (c < 0 || sigma <= 0) continue;
                double qv = FanSign[f] * ChainQ[c] * RhoStd / chainRho[c];
                double dp = qv < FanMaxFlow * sigma ? FanHeadPa * sigma * sigma * (1 - qv / (FanMaxFlow * sigma)) : 0;
                fanDp[f] = dp; fanQv[f] = qv;
                fanWatts[f] = FanIdleWatts + Math.Max(0, dp * qv) / FanEfficiency;
            }
            Prepared = false;
        }

        private double[] scratchAcc = new double[0];

                internal int Substeps(double[] chainQ, double[] grilleQ, double[] amount, double dt, double[] skyQ = null) { return 1; }

                internal void Advect(double[][] fields, int fieldCount, double[][] grilleSource, double[][] grilleOut,
            double[] chainQ, double[] grilleQ, double[] amount, double dt, int substeps, double[] skyQ = null, double[] skySource = null)
        {
            AdvectWithScratch(fields, fieldCount, grilleSource, grilleOut, chainQ, grilleQ, amount, dt, substeps, ref scratchAcc, skyQ, skySource);
        }

                internal void AdvectWithScratch(double[][] fields, int fieldCount, double[][] grilleSource, double[][] grilleOut,
            double[] chainQ, double[] grilleQ, double[] amount, double dt, int substeps, ref double[] scratch,
            double[] skyQ = null, double[] skySource = null)
        {
            int S = KeyCount;
            if (S == 0) return;
#if RW17
            // Every retained key is device-free and the existing writeback
            // deliberately preserves it. Do not allocate or clear a dense
            // matrix when there is no active component to advect.
            if (retainedPipeComponents != null && Array.TrueForAll(retainedPipeComponents, retained => retained))
                return;
#endif
            int need = S * S + S * (fieldCount + 1);
            if (scratch == null || scratch.Length < need) scratch = new double[need];
            Array.Clear(scratch, 0, need);
            int inVol = S * S, rhs0 = inVol + S;

            for (int g = 0; g < Grilles.Length; g++)
            {
                int key = GrilleKey[g];
                double v = grilleQ[g] * dt;
                if (key < 0 || v <= 0) continue;
                scratch[inVol + key] += v;
                for (int k = 0; k < fieldCount; k++) scratch[rhs0 + k * S + key] += v * grilleSource[k][g];
            }
            if (skyQ != null)
                for (int s = 0; s < Skies.Length && s < skyQ.Length; s++)
                {
                    int key = SkyKey[s];
                    double v = skyQ[s] * dt;
                    if (key < 0 || v <= 0) continue;
                    scratch[inVol + key] += v;
                    for (int k = 0; k < fieldCount; k++) scratch[rhs0 + k * S + key] += v * (skySource != null ? skySource[k] : 0);
                }

            for (int c = 0; c < ChainCount; c++)
            {
                int a = ChainStart[c], b = ChainEnd[c];
                double v = chainQ[c] * dt;
                if (a == b || v == 0) continue;
                int from = v > 0 ? a : b, to = v > 0 ? b : a;
                v = Math.Abs(v);
                scratch[inVol + to] += v;
                scratch[to * S + from] -= v;
            }

            const double hold = 1e-6;
            for (int s = 0; s < S; s++)
            {
                scratch[s * S + s] += scratch[inVol + s] + hold;
                int node = KeyNode[s];
                for (int k = 0; k < fieldCount; k++) scratch[rhs0 + k * S + s] += hold * fields[k][node];
            }

            for (int p = 0; p < S; p++)
            {
                double pivot = scratch[p * S + p];
                for (int r = p + 1; r < S; r++)
                {
                    double f = scratch[r * S + p];
                    if (f == 0) continue;
                    f /= pivot;
                    for (int c = p; c < S; c++) scratch[r * S + c] -= f * scratch[p * S + c];
                    for (int k = 0; k < fieldCount; k++) scratch[rhs0 + k * S + r] -= f * scratch[rhs0 + k * S + p];
                }
            }
            for (int p = S - 1; p >= 0; p--)
                for (int k = 0; k < fieldCount; k++)
                {
                    double sum = scratch[rhs0 + k * S + p];
                    for (int c = p + 1; c < S; c++) sum -= scratch[p * S + c] * scratch[rhs0 + k * S + c];
                    scratch[rhs0 + k * S + p] = sum / scratch[p * S + p];
                }

            for (int g = 0; g < Grilles.Length; g++)
            {
                int key = GrilleKey[g];
                double v = grilleQ[g] * dt;
                if (key < 0 || v >= 0) continue;
                for (int k = 0; k < fieldCount; k++) grilleOut[k][g] += -v * scratch[rhs0 + k * S + key];
            }

            for (int n = 0; n < NodeCount; n++)
            {
                int key = NodeKey[n];
                if (key < 0)
                {
                    int c = NodeChain[n];
                    if (c < 0) continue;
                    key = chainQ[c] >= 0 ? ChainStart[c] : ChainEnd[c];
                }
#if RW17
                // A zero-flow key's hold term samples only its first node.
                // Keep every disconnected node's own thermal and gas state.
                if (DetachedPipeKey(key)) continue;
#endif
                for (int k = 0; k < fieldCount; k++) fields[k][n] = scratch[rhs0 + k * S + key];
            }
        }

        internal void Publish()
        {
            var r = new DuctReadout(NodeCount, Grilles.Length, Fans.Length, Skies.Length);

            var through = new double[KeyCount];
            for (int g = 0; g < Grilles.Length; g++) if (GrilleKey[g] >= 0 && GrilleQ[g] > 0) through[GrilleKey[g]] += GrilleQ[g];
            for (int k = 0; k < Skies.Length; k++) if (SkyKey[k] >= 0 && SkyQ[k] > 0) through[SkyKey[k]] += SkyQ[k];
            for (int c = 0; c < ChainCount; c++)
            {
                if (ChainStart[c] == ChainEnd[c] || ChainQ[c] == 0) continue;
                through[ChainQ[c] > 0 ? ChainEnd[c] : ChainStart[c]] += Math.Abs(ChainQ[c]);
            }
            for (int n = 0; n < NodeCount; n++)
            {
                r.NodeT[n] = (float)NodeT[n]; r.NodeVapor[n] = (float)NodeVapor[n]; r.NodeOxygen[n] = (float)NodeOxygen[n];
                r.NodePressure[n] = (float)NodePressureAbs[n];
                double q = NodeKey[n] >= 0 ? through[NodeKey[n]] : NodeChain[n] >= 0 ? Math.Abs(ChainQ[NodeChain[n]]) : 0;
                double rho = Math.Max(0.005, NodePressureAbs[n] / (Rgas * Math.Max(20, NodeT[n] + 273.15)));
                r.NodeSpeed[n] = (float)(q * RhoStd / rho);
            }
            for (int g = 0; g < Grilles.Length; g++)
            {
                double rho = grilleOpen[g] ? grilleRho[g] : RhoStd;
                r.GrilleFlow[g] = (float)(GrilleQ[g] * RhoStd / Math.Max(0.005, rho));
                r.GrilleConnected[g] = GrilleKey[g] >= 0;
                r.GrilleId[g] = Grilles[g].Id;
            }
            for (int f = 0; f < Fans.Length; f++)
            {
                r.FanPressure[f] = (float)fanDp[f]; r.FanFlow[f] = (float)fanQv[f]; r.FanWatts[f] = (float)fanWatts[f];
                r.FanConnected[f] = FanChain[f] >= 0; r.FanId[f] = Fans[f].Id;
            }
            for (int k = 0; k < Skies.Length; k++)
            {
                int node = SkyKey[k] >= 0 ? KeyNode[SkyKey[k]] : -1;
                double rho = node >= 0 ? Math.Max(0.005, NodePressureAbs[node] / (Rgas * Math.Max(20, NodeT[node] + 273.15))) : RhoStd;
                r.SkyFlow[k] = (float)(SkyQ[k] * RhoStd / rho);
                r.SkyConnected[k] = node >= 0 && skyOpenNow[k];
                r.SkyId[k] = Skies[k].Id;
            }
            Readout = r;
        }
    }

        public sealed class DuctGasStep
    {
        public double[] ChainQ, GrilleQ, Amount, PortAbs, SkyQ;
        public double Dt;
        public int Substeps;
    }

        public sealed class DuctReadout
    {
        public readonly float[] NodeT, NodeVapor, NodeOxygen, NodePressure, NodeSpeed;
        public readonly float[] GrilleFlow;
        public readonly bool[] GrilleConnected;
        public readonly int[] GrilleId;
        public readonly float[] FanPressure, FanFlow, FanWatts;
        public readonly bool[] FanConnected;
        public readonly int[] FanId;
        public readonly float[] SkyFlow;
        public readonly bool[] SkyConnected;
        public readonly int[] SkyId;

        public DuctReadout(int nodes, int grilles, int fans, int skies = 0)
        {
            SkyFlow = new float[skies]; SkyConnected = new bool[skies]; SkyId = new int[skies];
            NodeT = new float[nodes]; NodeVapor = new float[nodes]; NodeOxygen = new float[nodes];
            NodePressure = new float[nodes]; NodeSpeed = new float[nodes];
            GrilleFlow = new float[grilles]; GrilleConnected = new bool[grilles]; GrilleId = new int[grilles];
            FanPressure = new float[fans]; FanFlow = new float[fans]; FanWatts = new float[fans];
            FanConnected = new bool[fans]; FanId = new int[fans];
        }
    }
}
