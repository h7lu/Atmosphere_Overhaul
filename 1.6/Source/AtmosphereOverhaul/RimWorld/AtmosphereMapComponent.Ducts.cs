using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {
        private readonly List<CompDuctNode> ductNodes = new List<CompDuctNode>();
        private readonly List<CompVentGrille> ductGrilles = new List<CompVentGrille>();
        private readonly List<CompDuctFan> ductFans = new List<CompDuctFan>();
        private bool ductTopologyDirty = true;
        private DuctNetwork ductNetwork;
        private DuctNetwork preparedDucts;
        private CompVentGrille[] ductGrilleComps = new CompVentGrille[0];
        private CompDuctFan[] ductFanComps = new CompDuctFan[0];
        private readonly List<CompRoofCowl> ductCowls = new List<CompRoofCowl>();
        private CompRoofCowl[] ductCowlComps = new CompRoofCowl[0];

        private List<DuctCellSave> ductSaved;
        private Dictionary<int, float> ductGrilleFlowSaved;

        internal DuctNetwork DuctNetworkForReadout { get { return ductNetwork; } }

        private readonly Dictionary<int, byte> ductOverlayNodes = new Dictionary<int, byte>();
        private Func<int, bool, int> ductOverlayLookup;

                internal void DrawDuctGrids(Material commonAtlas, Material hiddenAtlas)
        {
            if (ductNodes.Count == 0) return;
            if (ductOverlayLookup == null)
                ductOverlayLookup = (cell, hidden) => { int key = DuctNetwork.CellNodeKey(cell, hidden); return ductOverlayNodes.ContainsKey(key) ? key : -1; };
            ductOverlayNodes.Clear();
            foreach (CompDuctNode node in ductNodes)
            {
                if (!node.parent.Spawned || node.parent.Map != map) continue;
                IntVec3 p = node.parent.Position;
                byte layer = node.Layer;
                int key = DuctNetwork.CellNodeKey(p.z * map.Size.x + p.x, DuctNetwork.IsHiddenLayer(layer));

                if (!ductOverlayNodes.ContainsKey(key) || DuctNetwork.IsDeviceLayer(layer)) ductOverlayNodes[key] = layer;
            }
            CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);
            int width = map.Size.x, height = map.Size.z;
            int[] step = { 1, -1, width, -width };
            LinkDirections[] dir = { LinkDirections.Right, LinkDirections.Left, LinkDirections.Up, LinkDirections.Down };
            foreach (var pair in ductOverlayNodes)
            {
                int cell = pair.Key >> 1;
                IntVec3 c = new IntVec3(cell % width, 0, cell / width);
                if (!view.Contains(c)) continue;
                byte layer = pair.Value;
                bool hidden = DuctNetwork.IsHiddenLayer(layer);
                int mask = 0;
                for (int d = 0; d < 4; d++)
                {
                    if (d == 0 && c.x + 1 >= width || d == 1 && c.x <= 0 || d == 2 && c.z + 1 >= height || d == 3 && c.z <= 0) continue;
                    if (DuctNetwork.PickJoined(cell + step[d], layer, ductOverlayLookup) >= 0) mask |= (int)dir[d];
                }
                Vector3 centre = c.ToVector3ShiftedWithAltitude(AltitudeLayer.MapDataOverlay);
                if (hidden) centre.y += 0.003f;
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(centre, Quaternion.identity, Vector3.one),
                    MaterialAtlasPool.SubMaterialFromAtlas(hidden ? hiddenAtlas : commonAtlas, (LinkDirections)mask), 0);
            }
        }

        private bool ductIndexDirty = true;
        private readonly Dictionary<int, int> ductPlainGridSize = new Dictionary<int, int>();
        private readonly Dictionary<int, int> ductHiddenGridSize = new Dictionary<int, int>();

        private void EnsureDuctIndex()
        {
            if (!ductIndexDirty) return;
            ductIndexDirty = false;
            int width = map.Size.x;
            var plain = new HashSet<int>(); var hidden = new HashSet<int>();
            foreach (CompDuctNode node in ductNodes)
            {
                if (!node.parent.Spawned || node.parent.Map != map || !node.IsDuct) continue;
                IntVec3 p = node.parent.Position;
                (node.IsHiddenDuct ? hidden : plain).Add(p.z * width + p.x);
            }
            FillGridSizes(plain, ductPlainGridSize, width);
            FillGridSizes(hidden, ductHiddenGridSize, width);
        }

        private static void FillGridSizes(HashSet<int> cells, Dictionary<int, int> size, int width)
        {
            size.Clear();
            var stack = new Stack<int>(); var members = new List<int>();
            foreach (int start in cells)
            {
                if (size.ContainsKey(start)) continue;
                members.Clear(); stack.Push(start); size[start] = 0;
                while (stack.Count > 0)
                {
                    int u = stack.Pop(); members.Add(u);
                    int x = u % width;
                    if (x + 1 < width) Visit(u + 1, cells, size, stack);
                    if (x > 0) Visit(u - 1, cells, size, stack);
                    Visit(u + width, cells, size, stack);
                    Visit(u - width, cells, size, stack);
                }
                for (int i = 0; i < members.Count; i++) size[members[i]] = members.Count;
            }
        }

        private static void Visit(int v, HashSet<int> cells, Dictionary<int, int> size, Stack<int> stack)
        {
            if (cells.Contains(v) && !size.ContainsKey(v)) { size[v] = 0; stack.Push(v); }
        }

                internal void DuctGridsTouching(IntVec3 cell, bool floor, out int plainCells, out int hiddenCells)
        {
            EnsureDuctIndex();
            plainCells = hiddenCells = 0;
            int width = map.Size.x, height = map.Size.z;
            for (int d = 0; d < (floor ? 5 : 1); d++)
            {
                IntVec3 c = d == 0 ? cell : cell + GenAdj.CardinalDirections[d - 1];
                if (c.x < 0 || c.z < 0 || c.x >= width || c.z >= height) continue;
                int i = c.z * width + c.x, n;
                if (ductPlainGridSize.TryGetValue(i, out n) && n > plainCells) plainCells = n;
                if (ductHiddenGridSize.TryGetValue(i, out n) && n > hiddenCells) hiddenCells = n;
            }
        }

        internal void RegisterDuctNode(CompDuctNode node)
        {
            if (ductNodes.Contains(node)) return;
            ductNodes.Add(node);
            DuctNodeChanged(node);
        }

        internal void DeregisterDuctNode(CompDuctNode node)
        {
            if (ductNodes.Remove(node)) DuctNodeChanged(node);
        }

        private void DuctNodeChanged(CompDuctNode node)
        {
            ductIndexDirty = true;
#if RW17
            if (recovery != null && !boundedLaunchActive && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct &&
                node.Layer == DuctNetwork.LayerDevice && node.parent.Position.InBounds(map))
            {
                recoveryDeviceDirty = true;
                recoveryPipeCells.Add(node.parent.Position.z * map.Size.x + node.parent.Position.x);
                return;
            }
            // An in-flight worker still owns its graph and original grilles.
            // A plain pipe edit cannot redirect that payment.
            if (recovery != null && !boundedLaunchActive && node.Layer == DuctNetwork.LayerCommon &&
                node.parent.Position.InBounds(map) &&
                (boundedMapKind == AffineCycleAdmission.MapKind.StoppedFan ||
                 boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct))
            {
                int cell = node.parent.Position.z * map.Size.x + node.parent.Position.x;
                recoveryPipeCells.Add(cell);
                return;
            }
#endif
            ductTopologyDirty = true;
        }
        private void DuctDeviceChanged()
        {
#if RW17
            if (recovery != null && !boundedLaunchActive && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct)
            {
                recoveryDeviceDirty = true;
                return;
            }
#endif
            ductTopologyDirty = true;
        }
        internal void RegisterDuctGrille(CompVentGrille grille) { if (!ductGrilles.Contains(grille)) ductGrilles.Add(grille); DuctDeviceChanged(); }
        internal void DeregisterDuctGrille(CompVentGrille grille) { ductGrilles.Remove(grille); DuctDeviceChanged(); }
        internal void RegisterDuctFan(CompDuctFan fan) { if (!ductFans.Contains(fan)) ductFans.Add(fan); DuctDeviceChanged(); }
        internal void DeregisterDuctFan(CompDuctFan fan) { ductFans.Remove(fan); DuctDeviceChanged(); }
        internal void RegisterDuctCowl(CompRoofCowl cowl) { if (!ductCowls.Contains(cowl)) ductCowls.Add(cowl); ductTopologyDirty = true; }
        internal void DeregisterDuctCowl(CompRoofCowl cowl) { ductCowls.Remove(cowl); ductTopologyDirty = true; }
        internal IReadOnlyList<CompRoofCowl> DuctCowls { get { return ductCowls; } }
        // The fan rotation gizmo and grid choice use this notification.
        // General recovery stages the new registered geometry after collection;
        // unsupported layer/grid changes still fail that geometry preflight.
        internal void NotifyDuctLayoutChanged() { DuctDeviceChanged(); }

        private void PrepareDuctLaunch()
        {
            preparedDucts = null;
            if (engine == null) return;
            if (ductTopologyDirty && !gasManager.HasPendingDuctGas) RebuildDuctNetwork();
            DuctNetwork net = ductNetwork;
            if (net == null || settings == null || settings.CompressiblePressure <= 0f) return;
#if RW17
            if (!net.HasGrilles && boundedMapKind != AffineCycleAdmission.MapKind.GeneralDuct) return;
#else
            if (!net.HasGrilles) return;
#endif
#if RW17
            var sample = LaunchSample;
            if (sample != null)
            {
                if (!BoundedReceiversIntact()) throw new InvalidOperationException("Changed recovery hardware.");
                sample.Commands.ApplyTo(
                    Array.ConvertAll(net.Fans, f => f.Id), net.FanSpeed,
                    Array.ConvertAll(net.Grilles, g => g.Id), net.GrilleOpening);
                preparedDucts = net;
                return;
            }
#endif
            for (int g = 0; g < ductGrilleComps.Length && g < net.GrilleOpening.Length; g++)
            {
                CompVentGrille comp = ductGrilleComps[g];
                net.GrilleOpening[g] = comp != null && comp.parent.Spawned ? comp.EffectiveOpening : 0f;
            }
            for (int f = 0; f < ductFanComps.Length && f < net.FanSpeed.Length; f++)
            {
                CompDuctFan comp = ductFanComps[f];
                net.FanSpeed[f] = comp != null && comp.parent.Spawned ? comp.EffectiveSpeed : 0f;
            }
            if (net.Skies.Length > 0)
            {

                float windSq = settings.AmbientWindSpeed * settings.AmbientWindSpeed + settings.AmbientWindNorthSpeed * settings.AmbientWindNorthSpeed;
                float rhoOut = engine.AmbientSurfacePressurePa / (287.05f * Mathf.Max(20f, settings.AmbientTemperatureCelsius + 273.15f));
                float head = (float)DuctNetwork.CowlSuction * 0.5f * rhoOut * windSq;
                for (int k = 0; k < ductCowlComps.Length && k < net.SkyOpen.Length; k++)
                {
                    CompRoofCowl comp = ductCowlComps[k];
                    net.SkyOpen[k] = comp != null && comp.parent.Spawned && comp.UnderConstructedRoof ? 1f : 0f;
                    net.SkyWindHeadPa[k] = head;
                }
            }
            preparedDucts = net;
        }

        private DuctNetwork BuildRegisteredDuctGraph(out CompVentGrille[] receivers, out CompDuctFan[] fans,
            out CompRoofCowl[] cowls, bool general = false)
        {
            int width = map.Size.x, height = map.Size.z;
            var cells = new List<int>();
            var layers = new List<byte>();
            foreach (CompDuctNode node in ductNodes)
                if (node.parent.Spawned && node.parent.Map == map)
                {
                    cells.Add(node.parent.Position.z * width + node.parent.Position.x);
                    layers.Add(node.Layer);
                }
            var grilleSpecs = new List<DuctNetwork.GrilleSpec>();
            var grilleComps = new List<CompVentGrille>();
            foreach (CompVentGrille grille in ductGrilles)
            {
                if (!grille.parent.Spawned || grille.parent.Map != map) continue;
                IntVec3 port = grille.parent.Position, duct = grille.DuctCell;
                if (!port.InBounds(map) || !duct.InBounds(map)) continue;
                IntVec3 normal = grille.Props.floor ? IntVec3.Zero : grille.parent.Rotation.FacingCell;
                grilleSpecs.Add(new DuctNetwork.GrilleSpec { Port = port.z * width + port.x, Duct = duct.z * width + duct.x,
                    NormalX = normal.x, NormalZ = normal.z, Floor = grille.Props.floor, Hidden = grille.UsesHiddenGrid, Id = grille.parent.thingIDNumber });
                grilleComps.Add(grille);
            }
            var fanSpecs = new List<DuctNetwork.FanSpec>();
            var fanComps = new List<CompDuctFan>();
            foreach (CompDuctFan fan in ductFans)
            {
                if (!fan.parent.Spawned || fan.parent.Map != map) continue;
                IntVec3 c = fan.parent.Position, d = fan.parent.Rotation.FacingCell;
                fanSpecs.Add(new DuctNetwork.FanSpec { Cell = c.z * width + c.x, DirX = d.x, DirZ = d.z, Hidden = fan.UsesHiddenGrid, Id = fan.parent.thingIDNumber });
                fanComps.Add(fan);
            }
            var skySpecs = new List<DuctNetwork.SkySpec>();
            var cowlComps = new List<CompRoofCowl>();
            foreach (CompRoofCowl cowl in ductCowls)
            {
                if (!cowl.parent.Spawned || cowl.parent.Map != map) continue;
                IntVec3 c = cowl.parent.Position;
                CompVentGrille cowlGrille = cowl.parent.GetComp<CompVentGrille>();
                skySpecs.Add(new DuctNetwork.SkySpec { Duct = c.z * width + c.x, Hidden = cowlGrille != null && cowlGrille.UsesHiddenGrid, Id = cowl.parent.thingIDNumber });
                cowlComps.Add(cowl);
            }
            receivers = grilleComps.ToArray(); fans = fanComps.ToArray(); cowls = cowlComps.ToArray();
#if RW17
            if (general && (cells.Count > 1024 || receivers.Length > GuardedPortBlock.MaxPorts ||
                fans.Length > 1024 || cells.Count != ductNodes.Count || receivers.Length != ductGrilles.Count ||
                fans.Length != ductFans.Count || ductCowls.Count != 0))
                throw new InvalidOperationException("Unsupported registered general device geometry.");
#endif
            return cells.Count == 0 && !general ? null : new DuctNetwork(width, height, cells, grilleSpecs, fanSpecs, layers, skySpecs);
        }

        private void RebuildDuctNetwork(bool general = false)
        {
            ductTopologyDirty = false;
            var old = ductNetwork;
            var net = BuildRegisteredDuctGraph(out var receivers, out var fans, out var cowls, general);
            if (net == null)
            {
                ductNetwork = null; ductGrilleComps = new CompVentGrille[0]; ductFanComps = new CompDuctFan[0]; ductCowlComps = new CompRoofCowl[0];
                gasManager.Ducts = null; return;
            }
            TransferDuctState(old, net);
            ductNetwork = net;
            ductGrilleComps = receivers;
            ductFanComps = fans;
            ductCowlComps = cowls;
            gasManager.Ducts = net;
        }

                private void TransferDuctState(DuctNetwork old, DuctNetwork net)
        {
            int width = map.Size.x;
            var flowByEdge = new Dictionary<long, float>();
            var grilleFlow = new Dictionary<int, float>();
            var cellState = new Dictionary<int, DuctCellSave>();
            if (old != null)
            {
                foreach (DuctCellSave s in CaptureDuctCells(old)) cellState[s.cell] = s;
                CaptureDuctFlows(old, flowByEdge);
                for (int g = 0; g < old.Grilles.Length; g++) grilleFlow[old.Grilles[g].Id] = (float)old.GrilleQ[g];
            }
            else if (ductSaved != null)
            {
                foreach (DuctCellSave s in ductSaved)
                {
                    if (s == null) continue;
                    cellState[s.cell] = s;
                    if (s.qx != 0f) flowByEdge[EdgeKey(s.cell, 0)] = s.qx;
                    if (s.qz != 0f) flowByEdge[EdgeKey(s.cell, 1)] = s.qz;
                }
                if (ductGrilleFlowSaved != null) foreach (var pair in ductGrilleFlowSaved) grilleFlow[pair.Key] = pair.Value;
                ductSaved = null; ductGrilleFlowSaved = null;
            }
            for (int n = 0; n < net.NodeCount; n++)
            {
                int cell = net.NodeCell[n];
                DuctCellSave s;
                if (cellState.TryGetValue(cell, out s))
                {
                    net.NodeT[n] = s.t; net.NodeVapor[n] = s.e; net.NodeMist[n] = s.m; net.NodeOxygen[n] = s.o;
                    if (s.gas != null && s.gasConc != null)
                        for (int k = 0; k < s.gas.Count && k < s.gasConc.Count; k++)
                        {
                            double[] conc;
                            if (!net.GasConc.TryGetValue(s.gas[k], out conc)) { conc = new double[net.NodeCount]; net.GasConc[s.gas[k]] = conc; }
                            conc[n] = s.gasConc[k];
                        }
                }
                else if (engine != null && (uint)cell < (uint)engine.Size)
                {
                    int sample = OpenSampleCell(cell);
                    if (sample >= 0)
                    {
                        net.NodeT[n] = engine.Temperature.Read[sample]; net.NodeVapor[n] = engine.Moisture.Read[sample];
                        net.NodeMist[n] = 0; net.NodeOxygen[n] = engine.Oxygen.Read[sample];
                    }
                }
            }
            for (int c = 0; c < net.ChainCount; c++)
            {
                int a = net.ChainCells[net.ChainCellStart[c]], b = net.ChainCells[net.ChainCellStart[c] + 1];
                float q;
                int ca = net.NodeCell[a], cb = net.NodeCell[b];
                if (flowByEdge.TryGetValue(EdgeKeyBetween(ca, cb, width, out int sign), out q)) net.ChainQ[c] = q * sign;
            }
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                float q;
                if (grilleFlow.TryGetValue(net.Grilles[g].Id, out q)) net.GrilleQ[g] = q;
            }
            if (old != null)
                for (int k = 0; k < net.Skies.Length; k++)
                    for (int j = 0; j < old.Skies.Length; j++)
                        if (old.Skies[j].Id == net.Skies[k].Id) { net.SkyQ[k] = old.SkyQ[j]; break; }
        }

                private int OpenSampleCell(int cell, LocalAtmosphereEngine geometry = null)
        {
            geometry = geometry ?? engine;
            if (geometry.ObstacleMask[cell] > 0f) return cell;
            int width = geometry.Width, x = cell % width, z = cell / width;
            if (x + 1 < width && geometry.ObstacleMask[cell + 1] > 0f) return cell + 1;
            if (x > 0 && geometry.ObstacleMask[cell - 1] > 0f) return cell - 1;
            if (z + 1 < geometry.Height && geometry.ObstacleMask[cell + width] > 0f) return cell + width;
            if (z > 0 && geometry.ObstacleMask[cell - width] > 0f) return cell - width;
            return -1;
        }

        private static long EdgeKey(int cell, int axis) { return (long)cell * 2 + axis; }

                private static long EdgeKeyBetween(int a, int b, int width, out int sign)
        {
            int d = b - a;
            if (d == 1) { sign = 1; return EdgeKey(a, 0); }
            if (d == -1) { sign = -1; return EdgeKey(b, 0); }
            if (d == width) { sign = 1; return EdgeKey(a, 1); }
            sign = -1; return EdgeKey(b, 1);
        }

        private void CaptureDuctFlows(DuctNetwork net, Dictionary<long, float> flowByEdge)
        {
            int width = map.Size.x;
            for (int c = 0; c < net.ChainCount; c++)
                for (int j = 0; j + 1 < net.ChainCellCount[c]; j++)
                {
                    int a = net.NodeCell[net.ChainCells[net.ChainCellStart[c] + j]], b = net.NodeCell[net.ChainCells[net.ChainCellStart[c] + j + 1]];
                    long key = EdgeKeyBetween(a, b, width, out int sign);
                    flowByEdge[key] = (float)net.ChainQ[c] * sign;
                }
        }

        private List<DuctCellSave> CaptureDuctCells(DuctNetwork net)
        {
            var list = new List<DuctCellSave>(net.NodeCount);
            var flows = new Dictionary<long, float>();
            CaptureDuctFlows(net, flows);
            for (int n = 0; n < net.NodeCount; n++)
            {
                int cell = net.NodeCell[n];
                var s = new DuctCellSave { cell = cell, t = (float)net.NodeT[n], e = (float)net.NodeVapor[n], m = (float)net.NodeMist[n], o = (float)net.NodeOxygen[n] };
                float q;
                if (flows.TryGetValue(EdgeKey(cell, 0), out q)) s.qx = q;
                if (flows.TryGetValue(EdgeKey(cell, 1), out q)) s.qz = q;
                foreach (var pair in net.GasConc)
                {
                    double v = pair.Value[n];
                    if (v <= 0) continue;
                    if (s.gas == null) { s.gas = new List<string>(); s.gasConc = new List<float>(); }
                    s.gas.Add(pair.Key); s.gasConc.Add((float)v);
                }
                list.Add(s);
            }
            return list;
        }

        private void ExposeDucts()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                ductSaved = ductNetwork != null ? CaptureDuctCells(ductNetwork) : null;
                ductGrilleFlowSaved = null;
                if (ductNetwork != null)
                {
                    ductGrilleFlowSaved = new Dictionary<int, float>();
                    for (int g = 0; g < ductNetwork.Grilles.Length; g++) ductGrilleFlowSaved[ductNetwork.Grilles[g].Id] = (float)ductNetwork.GrilleQ[g];
                }
            }
            Scribe_Collections.Look(ref ductSaved, "ductCells", LookMode.Deep);
            Scribe_Collections.Look(ref ductGrilleFlowSaved, "ductGrilleFlows", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.Saving && ductNetwork != null) { ductSaved = null; ductGrilleFlowSaved = null; }
            if (Scribe.mode == LoadSaveMode.PostLoadInit) ductTopologyDirty = true;
        }

        private void PrepareDuctStepUnsafe(LocalAtmosphereSettings stepSettings)
        {
            engine.PrepareDucts(preparedDucts, stepSettings);
        }

        private readonly List<int> ductTouchedCells = new List<int>();

                private void CompleteDuctStepUnsafe(LocalAtmosphereSettings stepSettings)
        {
            DuctNetwork net = engine.Ducts;
            engine.DetachDuctsForFinish();
            if (net == null) return;
            ductTouchedCells.Clear();
            int substeps = engine.FinishDucts(net, stepSettings, ductTouchedCells);
            if (substeps <= 0) return;
            for (int n = 0; n < ductTouchedCells.Count; n++) temporalPatchManager.AcceptAirMoverOutlet(engine, ductTouchedCells[n]);
            int m = net.Grilles.Length;
            float ambient = engine.AmbientSurfacePressurePa;
            var record = new DuctGasStep
            {
                ChainQ = (double[])net.ChainQ.Clone(), GrilleQ = (double[])net.GrilleQ.Clone(),
                Amount = (double[])net.NodeAmount.Clone(), Dt = net.LastDt, Substeps = substeps, PortAbs = new double[m],
                SkyQ = net.SkyQ.Length > 0 ? (double[])net.SkyQ.Clone() : null
            };
            for (int g = 0; g < m; g++)
            {
                int c = net.Grilles[g].Port;
                record.PortAbs[g] = (uint)c < (uint)engine.Size ? Math.Max(1000f, ambient + engine.StoredPressureAt(c)) : DuctNetwork.Pstd;
            }
            PublishDuctStep(net,record);
        }

        private void PublishDuctStep(DuctNetwork net,DuctGasStep record)
        {
#if RW17
            if (boundedDuctCycle!=null)
            {
                boundedDuctCycle.Enqueue(net,record);
                return;
            }
#endif
            lock (net.GasLock) net.PendingGas.Add(record);
        }

        private void CompleteDuctsMainThread()
        {
            DuctNetwork net = ductNetwork;
            if (net == null) return;
#if RW17
            if (boundedMapGraph != null && boundedDuctCycle != null)
                gasManager.ApplyBoundedDuctGas(net, engine.ObstacleMask,
                    general:boundedMapKind==AffineCycleAdmission.MapKind.GeneralDuct);
            else
#endif
                gasManager.ApplyPendingDuctGasIfIdle();
            DuctReadout r = net.Readout;
            if (r == null) return;
            for (int f = 0; f < ductFanComps.Length && f < r.FanWatts.Length; f++)
                if (ductFanComps[f] != null && ductFanComps[f].parent.Spawned) ductFanComps[f].SetDrawWatts(r.FanWatts[f]);
        }

        internal bool TryGetDuctCellReadout(IntVec3 cell, bool hidden, out float celsius, out float pressurePa, out float speed, out float oxygen)
        {
            celsius = pressurePa = speed = oxygen = 0f;
            DuctNetwork net = ductNetwork;
            DuctReadout r = net != null ? net.Readout : null;
            if (r == null) return false;
            int n = net.NodeOf(cell.z * map.Size.x + cell.x, hidden);
            if (n < 0 || n >= r.NodeT.Length) return false;
            celsius = r.NodeT[n]; pressurePa = r.NodePressure[n]; speed = r.NodeSpeed[n]; oxygen = r.NodeOxygen[n];
            return true;
        }

        internal bool TryGetDuctGrilleReadout(Thing grille, out bool connected, out float flow)
        {
            connected = false; flow = 0f;
            DuctNetwork net = ductNetwork;
            if (net == null) return false;
            for (int g = 0; g < net.Grilles.Length; g++)
            {
                if (net.Grilles[g].Id != grille.thingIDNumber) continue;
                connected = net.GrilleKey[g] >= 0;
                DuctReadout r = net.Readout;
                if (r != null && g < r.GrilleFlow.Length) flow = r.GrilleFlow[g];
                return true;
            }
            return false;
        }

        internal bool TryGetDuctSkyReadout(Thing cowl, out bool connected, out float flow)
        {
            connected = false; flow = 0f;
            DuctNetwork net = ductNetwork;
            DuctReadout r = net != null ? net.Readout : null;
            if (r == null) return false;
            for (int k = 0; k < r.SkyId.Length; k++)
            {
                if (r.SkyId[k] != cowl.thingIDNumber) continue;
                connected = r.SkyConnected[k]; flow = r.SkyFlow[k];
                return true;
            }
            return false;
        }

        internal bool TryGetDuctFanReadout(Thing fan, out bool connected, out float pressure, out float flow, out float watts)
        {
            connected = false; pressure = flow = watts = 0f;
            DuctNetwork net = ductNetwork;
            if (net == null) return false;
            for (int f = 0; f < net.Fans.Length; f++)
            {
                if (net.Fans[f].Id != fan.thingIDNumber) continue;
                connected = net.FanChain[f] >= 0;
                DuctReadout r = net.Readout;
                if (r != null && f < r.FanWatts.Length) { pressure = r.FanPressure[f]; flow = r.FanFlow[f]; watts = r.FanWatts[f]; }
                return true;
            }
            return false;
        }
    }

        public sealed class DuctCellSave : IExposable
    {
        public int cell;
        public float t = 20f, e, m, o = 21f, qx, qz;
        public List<string> gas;
        public List<float> gasConc;

        public void ExposeData()
        {
            Scribe_Values.Look(ref cell, "c");
            Scribe_Values.Look(ref t, "t", 20f);
            Scribe_Values.Look(ref e, "e");
            Scribe_Values.Look(ref m, "m");
            Scribe_Values.Look(ref o, "o", 21f);
            Scribe_Values.Look(ref qx, "qx");
            Scribe_Values.Look(ref qz, "qz");
            Scribe_Collections.Look(ref gas, "gas", LookMode.Value);
            Scribe_Collections.Look(ref gasConc, "gasConc", LookMode.Value);
        }
    }
}
