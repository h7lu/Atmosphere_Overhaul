using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Verse;
using AtmosphereOverhaul.Simulation;

partial class BoundaryTransfer
{
    // Actual AO density accessors and managed save method are injected by run.py.
    // Stand in for the game's packed grid, dirty notification and gas definitions.
    sealed partial class Receiver
    {
        enum GasType { BlindSmoke,ToxGas,RotStink,DeadlifeDust }
        enum AtmosphereGasStorageMode { VanillaGasGridBridge,ManagedScalar }
        sealed class AtmosphereGasDef
        {
            internal string defName;
            internal float maxDensity=255;
            internal AtmosphereGasStorageMode storageMode;
            internal GasType backingVanillaGasType=GasType.ToxGas;
        }
        sealed class AtmosphereGasState
        {
            internal AtmosphereGasDef Def=new AtmosphereGasDef();
            internal float[] Density=new float[55];
        }
        static class Mathf
        {
            public static float Min(float x,float y) => Math.Min(x,y);
            public static int Min(int x,int y) => Math.Min(x,y);
            public static int RoundToInt(float x) => (int)Math.Round(x);
            public static float Clamp(float x,float lo,float hi) => Math.Clamp(x,lo,hi);
        }
        DuctNetwork Ducts;
        object scheduledGasTask;
        readonly List<DuctGasStep> ductStepsScratch=new List<DuctGasStep>();
        readonly (int x,int z) Size=(11,5);
        double[] ductSrc=new double[3],ductOut=new double[3],ductAcc=new double[3];
        double[][] ductField=new double[1][],ductSrcField=new double[1][],ductOutField=new double[1][];
        int ManagedRevision,dirty;
        Action<int> observeDirtyCell, beforeRawWrite;
        int uniqueID=7;
        bool gridAvailable=true;
        void DirtyGasCell(int i) { dirty++; observeDirtyCell?.Invoke(i); }
        void EnsureInitialized(int n) { Need(n==55,"grid size"); }
        void ExposeAirMoverGasTransfers() {}
        Receiver map=>this;
        Receiver gasGrid=>gridAvailable?this:null;
        Receiver cellIndices=>this;
        int NumGridCells=>55;
        uint[] packed=new uint[55];
        uint GetDirect(int i) => packed[i];
        void SetDirect(int i,byte a,byte b,byte c,byte d)
        {
            beforeRawWrite?.Invoke(i);
            packed[i]=(uint)(a | b<<8 | c<<16 | d<<24);
        }
        readonly List<AtmosphereGasState> gases=new List<AtmosphereGasState>{
            new AtmosphereGasState { Def=new AtmosphereGasDef{ defName="toxic" } },
            new AtmosphereGasState { Def=new AtmosphereGasDef{ defName="test",storageMode=AtmosphereGasStorageMode.ManagedScalar } },
            new AtmosphereGasState { Def=new AtmosphereGasDef{ defName=SmokeSpecies,backingVanillaGasType=GasType.BlindSmoke } }
        };
        DuctDeliveries ledger=new DuctDeliveries(7,11,5);
        const int Cell=26, Smoke=2;
        const string SmokeSpecies="AO_BlindSmoke";
        const double R07Carry=4.504956842734019;
        const uint FullSmokeWord=0xa0b0c0ffu, FreeSmokeWord=0xa0b0c0fau, FourPaidSmokeWord=0xa0b0c0feu;
        double Pay(int k,bool open=true,int owner=7,int cell=Cell)
        {
            var state=gases[k];
            bool bridge=state.Def.storageMode==AtmosphereGasStorageMode.VanillaGasGridBridge;
            return ledger.Pay(owner,cell,state.Def.defName,open,bridge,state.Def.maxDensity,
                ()=>ReadGasDensity(state,cell),v=>WriteGasDensity(state,cell,v));
        }
        void SaveFields()
        {
            ExposeData();
            // The packed word uses a test-specific field instead of a full game GasGrid.
            Scribe_Values.Look(ref packed[Cell],"testPacked");
            string text=Scribe.mode==LoadSaveMode.Saving ? ledger.Capture() : null;
            Scribe_Values.Look(ref text,"aoDuctDelivery");
            if(Scribe.mode==LoadSaveMode.LoadingVars) ledger=DuctDeliveries.Restore(uniqueID,Size.x,Size.z,text);
        }
        Receiver Reload()
        {
            var next=new Receiver();
            string file=Path.GetFullPath(Guid.NewGuid().ToString("N")+".xml");
            try
            {
                SafeSaver.Save(file,"map",SaveFields);
                Scribe.loader.InitLoading(file);
                next.SaveFields();
                return next;
            }
            finally { Scribe.ForceStop(); File.Delete(file); }
        }
        static void RejectPayment(Action action,string label)
        {
            try { action(); }
            catch(InvalidOperationException) { return; }
            throw new Exception("Accepted " + label);
        }

        void CheckCheckpointSpecies()
        {
            var net = Ducts = Line();
            gases.Clear();
            for (int i = 0; i < 65; i++)
                gases.Add(new AtmosphereGasState { Def = new AtmosphereGasDef { defName = "species" + i } });
            RejectPayment(() => RequireBoundedCheckpointSpecies(net), "65 possible checkpoint species");
            gases.RemoveAt(64);
            RequireBoundedCheckpointSpecies(net);

            net.GasTakeCarry["species0"] = new[] { 0d, 0, .125, 0 };
            net.GasTakeCarry["species1"] = new double[net.Grilles.Length];
            string old = net.CaptureBoundedHistory(uniqueID, 20, true);
            Need(Line().RestoreBoundedHistory(uniqueID, 20, true, old).CaptureBoundedHistory(uniqueID, 20, true) == old,
                "existing checkpoint with an empty carry row must still round trip");
            net.PendingGas.Add(new DuctGasStep {
                GrilleQ = new double[net.Grilles.Length], ChainQ = new double[net.ChainCount], Amount = net.NodeAmount,
                PortAbs = Enumerable.Repeat(DuctNetwork.Pstd, net.Grilles.Length).ToArray(), Dt = .2, Substeps = 1
            });
            ApplyBoundedDuctGas(net, Enumerable.Repeat(1f, 55).ToArray());
            Need(net.GasTakeCarry.Count == 1 && net.GasTakeCarry["species0"][2] == .125,
                "settled drain keeps nonzero take carry and omits idle rows");
            Need(net.PreviewBoundedCheckpoint(uniqueID, 21, true, ledger).History != null,
                "settled drain remains checkpointable at the species limit");
        }

        // Test-owned isolated checkpoint withdrawal (moved from AtmosphereGasManager).
        // This intervention is accounted separately from the two real payment
        // attempts at the original cell.
        internal string ReleaseBoundedBridge(DuctDeliveries ledger, int cell, string species,
            float[] settledMask, string history, int tick)
        {
            var gas = gases.Single(g => g.Def != null && g.Def.defName == species);
            if (scheduledGasTask != null || HasPendingDuctGas || map.gasGrid == null
                || gas.Def.storageMode != AtmosphereGasStorageMode.VanillaGasGridBridge
                || gas.Def.backingVanillaGasType != GasType.BlindSmoke || gas.Def.maxDensity != 255f)
                throw new InvalidOperationException("Unsettled receiver or wrong bridge.");
            int owner = map.uniqueID;
            uint before = map.gasGrid.GetDirect(cell);
            Func<float> read = () => ReadGasDensity(gas, cell);
            Action<float> write = value => WriteGasDensity(gas, cell, value);
            Func<double> pay = () => ledger.Pay(owner, cell, species, true, true, gas.Def.maxDensity, read, write);
            if (settledMask != null && (Ducts == null || ledger.CanServiceAlongside(Ducts)))
            {
                if (history != null || tick != -1)
                    throw new InvalidOperationException("Invalid map-owned release.");
                pay = () =>
                {
                    double prior = ledger.Due(cell, species);
                    RepayMapDeliveries(ledger, settledMask);
                    return prior - ledger.Due(cell, species);
                };
            }
            else if (settledMask != null)
            {
                // The paused partial restore has a verified graph and no
                // worker. Exercise the map collector's actual payment path
                // between two exclusive handoffs, without another gas step.
                var graph = Ducts;
                if (graph == null || graph.Grilles.Length != 4 || graph.Grilles[1].Port != cell ||
                    tick < 0 || string.IsNullOrEmpty(history))
                    throw new InvalidOperationException("Missing restored payment identity.");
                pay = () =>
                {
                    double prior = ledger.Due(cell, species);
                    if (graph != Ducts || !ledger.ReturnToSurvivors(owner, graph, true, history, tick) ||
                        (graph.GasGiveCarry.TryGetValue(species, out var gives) ? gives[1] : 0) != prior ||
                        ledger.Due(cell, species) != 0)
                        throw new InvalidOperationException("Restored payment handoff failed.");
                    RepaySettledGives(graph, settledMask);
                    double residual = gives?[1] ?? 0;
                    if (!ledger.Collect(owner, graph, true) || ledger.Due(cell, species) != residual)
                        throw new InvalidOperationException("Restored payment recollection failed.");
                    return prior - residual;
                };
            }
            int graphGives = Ducts?.GasGiveCarry.Count ?? 0;
            if (graphGives != 0 || Ducts?.Prepared == true)
                throw new InvalidOperationException("Conflicting restored graph.");
            double due = ledger.Due(cell, species);
            if (read() != 255 || due < 1 || !double.IsFinite(due)
                || pay() != 0 || map.gasGrid.GetDirect(cell) != before)
                throw new InvalidOperationException("Missing saturated receiver or unsettled ownership.");
            write(250);
            uint freed = map.gasGrid.GetDirect(cell);
            if (freed != ((before & 0xffffff00u) | 250u))
                throw new InvalidOperationException("Independent release readback.");
            double paid = pay();
            uint after = map.gasGrid.GetDirect(cell);
            double second = pay();
            uint repeated = map.gasGrid.GetDirect(cell);
            double remaining = ledger.Due(cell, species);
            if (paid != Math.Min(5, Math.Floor(due)) || remaining != due - paid || second != 0
                || after != freed + (uint)paid || repeated != after || (Ducts?.GasGiveCarry.Count ?? 0) != 0
                || HasPendingDuctGas)
                throw new InvalidOperationException("Incorrect original-cell payment.");
            return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:R},{5:R},{6:R},{7:R},{8},{9}",
                before, freed, after, repeated, due, paid, remaining, second, Ducts?.GasGiveCarry.Count ?? 0,
                HasPendingDuctGas ? 1 : 0);
        }

        void CheckRestoredRelease(double due)
        {
            var source = Line();
            source.GasConc[SmokeSpecies] = new double[source.NodeCount];
            source.GasGiveCarry[SmokeSpecies] = new[] { 0d, due, 0, 0 };
            Need(ledger.Collect(uniqueID, source, true), "collected original-cell smoke");
            string history = source.CaptureBoundedHistory(uniqueID, 20, true);
            Ducts = Line().RestoreBoundedHistory(uniqueID, 20, true, history);
            packed[Cell] = FullSmokeWord;
            ReleaseBoundedBridge(ledger, Cell, SmokeSpecies, Enumerable.Repeat(1f, 55).ToArray(), history, 20);
            Need(packed[Cell] == FullSmokeWord && ledger.Due(Cell, SmokeSpecies) == due - 5,
                "restored release makes one payment and repeats without a second payment");
            if (due == 5)
                Need(ledger.ReturnToSurvivors(uniqueID, Ducts, true, history, 20) && Ducts.GasGiveCarry.Count == 0 &&
                    !ledger.ReturnToSurvivors(uniqueID, Ducts, true, history, 21),
                    "settled empty handoff accepts only the verified history");
        }

        void DrainAndRemove(bool keepRetired)
        {
            var net=Ducts=new DuctNetwork(11,5,new[]{24,25,26},new[]{
                new DuctNetwork.GrilleSpec{Id=10,Duct=24,Port=24,Floor=true},
                new DuctNetwork.GrilleSpec{Id=11,Duct=26,Port=26,Floor=true}},
                new DuctNetwork.FanSpec[0]);
            Need(net.GrilleKey[0]==net.GrilleKey[1] && net.GrilleKey[0]>=0,"common key");
            var step=new DuctGasStep { GrilleQ=new[]{.625,-.625}, ChainQ=new double[net.ChainCount],
                Amount=net.NodeAmount, PortAbs=new[]{DuctNetwork.Pstd,DuctNetwork.Pstd}, Dt=.2, Substeps=1 };
            const uint full=0xa0b0ff07, free=0xa0b0fa07, paid=0xa0b0fb07;
            var mask=new float[55];
            mask[Cell]=1;
            packed[24]=100u<<8;
            packed[Cell]=full;
            net.PendingGas.Add(step);
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"queued map repayment");
            ApplyPendingDuctGas();
            double due=net.GasGiveCarry["toxic"][1];
            Need(ReadGasDensity(gases[0],24)==98 && net.GasTakeCarry["toxic"][0]==.5 &&
                due>1.99 && due<2 && packed[Cell]==full && net.GasAmountRef==step.Amount && net.PendingGas.Count==0,
                "real saturated drain");
            RejectPayment(()=>net.RetireBoundedReceiver(11,Cell,true),"retirement with graph-owned gives");
            Need(ledger.Collect(uniqueID,net,true) && ledger.Due(Cell,"toxic")==due,"saturated handoff");
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"live graph after ledger handoff");
            net.RetireBoundedReceiver(11,Cell,true);
            RejectPayment(()=>net.RetireBoundedReceiver(11,Cell,true),"duplicate retirement");
            Need(net.BoundedTransportRetired && !net.BoundedOwnsTransport && net.GasGiveCarry.Count==0 &&
                net.GasTakeCarry["toxic"][0]==.5 && net.GasAmountRef==step.Amount,
                "retirement preserves old history without delivery ownership");

            if(!keepRetired) Ducts=null;
            var cells=ledger.PendingCells(uniqueID,Size.x,Size.z);
            Need(cells.Length==1 && cells[0]==(Cell,"toxic"),"original-cell debt identity");
            cells[0]=(24,"toxic");
            RepayMapDeliveries(ledger,mask);
            Need(packed[Cell]==full && ledger.Due(Cell,"toxic")==due,"full receiver retains its debt");

            packed[Cell]=free;
            int before=dirty;
            scheduledGasTask=new object();
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"outstanding gas handle");
            scheduledGasTask=null;
            gridAvailable=false;
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"unavailable map gas grid");
            gridAvailable=true;
            uniqueID=8;
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"wrong map owner");
            uniqueID=7;
            RejectPayment(()=>RepayMapDeliveries(new DuctDeliveries(uniqueID,55,1),mask),"wrong ledger dimensions");
            if(keepRetired)
            {
                net.PendingGas.Add(step);
                RejectPayment(()=>RepayMapDeliveries(ledger,mask),"retired graph with a queue");
                net.PendingGas.Clear();
                net.GasGiveCarry["toxic"]=new[]{0d,1d};
                RejectPayment(()=>RepayMapDeliveries(ledger,mask),"retired graph with conflicting gives");
                net.GasGiveCarry.Clear();
            }
            mask[Cell]=0;
            RepayMapDeliveries(ledger,mask);
            mask[Cell]=float.PositiveInfinity;
            RepayMapDeliveries(ledger,mask);
            mask[Cell]=1;
            var toxic=gases[0];
            gases.RemoveAt(0);
            RepayMapDeliveries(ledger,mask);
            gases.Insert(0,toxic);
            gases.Add(toxic);
            RepayMapDeliveries(ledger,mask);
            gases.RemoveAt(gases.Count-1);
            toxic.Def.backingVanillaGasType=(GasType)int.MaxValue;
            RepayMapDeliveries(ledger,mask);
            toxic.Def.backingVanillaGasType=GasType.ToxGas;
            Need(packed[Cell]==free && ReadGasDensity(toxic,24)==98 && dirty==before && ledger.Due(Cell,"toxic")==due,
                "blocked, unavailable or contradictory destinations retain the original balance");

            RepayMapDeliveries(ledger,mask);
            RepayMapDeliveries(ledger,mask);
            Need(packed[Cell]==paid && ReadGasDensity(toxic,24)==98 && dirty==before+1 && ledger.Due(Cell,"toxic")==due-1,
                "one original-cell payment preserves sibling bytes and retains fraction");
            var loaded=Reload();
            loaded.RepayMapDeliveries(loaded.ledger,mask);
            Need(loaded.Ducts==null && loaded.packed[Cell]==paid && loaded.dirty==0 && loaded.ledger.Due(Cell,"toxic")==due-1,
                "graphless reload does not replay payment");
            Console.WriteLine($"PASS old drain took 2, map paid 1, retained {due-1:R} with {(keepRetired?"retired":"no")} graph");
        }

        void PayEmptyGeneralMapDebt()
        {
            var graph=Ducts=new DuctNetwork(11,5,Array.Empty<int>(),Array.Empty<DuctNetwork.GrilleSpec>(),Array.Empty<DuctNetwork.FanSpec>());
            ledger=DuctDeliveries.Restore(uniqueID,11,5,"1:7:11:5:1|26:AO_BlindSmoke:2.5");
            string history=graph.CaptureBoundedHistory(uniqueID,20,true,true);
            Need(ledger.KeepGeneralDebt(uniqueID,graph,true,history,20),"empty general map debt owner");
            var step=new DuctGasStep { GrilleQ=Array.Empty<double>(),ChainQ=Array.Empty<double>(),
                Amount=Array.Empty<double>(),PortAbs=Array.Empty<double>(),Dt=.2,Substeps=1 };
            graph.PendingGas.Add(step);
            var mask=Enumerable.Repeat(1f,55).ToArray();
            packed[Cell]=FreeSmokeWord;
            RejectPayment(()=>RepayMapDeliveries(ledger,mask,general:true),"empty queued drain");
            ApplyBoundedDuctGas(graph,mask);
            Need(graph.PendingGas.Count==0 && graph.GasAmountRef==step.Amount && packed[Cell]==FreeSmokeWord,
                "empty graph gas receipt");
            RepayMapDeliveries(ledger,mask,general:true);
            RepayMapDeliveries(ledger,mask,general:true);
            Need(packed[Cell]==0xa0b0c0fcu && ledger.Due(Cell,SmokeSpecies)==.5 && dirty==1,
                "empty general original-cell payment once");
            Console.WriteLine("PASS empty graph gas receipt and independent map payment");
        }

        // a Recovery handoff deposits each settled balance into its
        // original open cell at once, whatever graph Recovery leaves behind.
        void DepositAtHandoff()
        {
            var graph=Ducts=SmokeGraph();
            ledger=DuctDeliveries.Restore(uniqueID,11,5,"1:7:11:5:2|23:AO_BlindSmoke:1|26:AO_BlindSmoke:2.5");
            var mask=Enumerable.Repeat(1f,55).ToArray();
            mask[23]=0;
            packed[23]=FreeSmokeWord;
            packed[Cell]=FreeSmokeWord;
            graph.PendingGas.Add(new DuctGasStep { GrilleQ=new double[graph.Grilles.Length],ChainQ=new double[graph.ChainCount],
                Amount=graph.NodeAmount,PortAbs=Enumerable.Repeat(DuctNetwork.Pstd,graph.Grilles.Length).ToArray(),Dt=.2,Substeps=1 });
            RejectPayment(()=>DepositHandoffDeliveries(ledger,mask),"handoff with queued duct gas");
            graph.PendingGas.Clear();
            scheduledGasTask=new object();
            RejectPayment(()=>DepositHandoffDeliveries(ledger,mask),"handoff with an outstanding gas handle");
            scheduledGasTask=null;
            RejectPayment(()=>DepositHandoffDeliveries(ledger,new float[54]),"handoff with a wrong mask");
            Need(packed[Cell]==FreeSmokeWord && ledger.Due(Cell,SmokeSpecies)==2.5,"rejected handoff pays nothing");
            DepositHandoffDeliveries(ledger,mask);
            Need(packed[Cell]==0xa0b0c0fcu && packed[23]==FreeSmokeWord && dirty==1 &&
                ledger.Due(Cell,SmokeSpecies)==.5 && ledger.Due(23,SmokeSpecies)==1 &&
                ledger.OwedSummary()=="2 cell/species, total 1.5, max 1",
                "handoff deposits whole bridge units into the open cell and reports what no cell can hold");
            Console.WriteLine("PASS Recovery handoff deposit: paid 2, left 1.5 (closed cell and bridge fraction)");
        }

        void PayGeneralMapDebt()
        {
            var graph=Ducts=SmokeGraph();
            const int retired=23;
            var mask=Enumerable.Repeat(1f,55).ToArray();
            ledger=DuctDeliveries.Restore(uniqueID,Size.x,Size.z,"1:7:11:5:1|23:AO_BlindSmoke:2.5");
            string history=graph.CaptureBoundedHistory(uniqueID,20,true,true);
            Need(ledger.KeepGeneralDebt(uniqueID,graph,true,history,20),"verified general map debt");
            graph.GasGiveCarry[SmokeSpecies]=new[]{0d,0d,.125d};
            packed[retired]=FreeSmokeWord;
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"general debt on historical service path");
            mask[retired]=0;
            RepayMapDeliveries(ledger,mask,general:true);
            Need(packed[retired]==FreeSmokeWord && ledger.Due(retired,SmokeSpecies)==2.5,"blocked retired receiver");
            mask[retired]=1;
            RepayMapDeliveries(ledger,mask,general:true);
            RepayMapDeliveries(ledger,mask,general:true);
            Need(packed[retired]==0xa0b0c0fcu && ledger.Due(retired,SmokeSpecies)==.5 &&
                graph.GasGiveCarry[SmokeSpecies][2]==.125d && packed[Cell]==0,
                "original cell payment independent of live graph gives");
            Console.WriteLine("PASS general map debt, blocked and repeated retired-cell payment, live graph gives retained");
        }

        void PayCoincidentGeneralResidue()
        {
            var graph=Ducts=SmokeGraph();
            var mask=Enumerable.Repeat(1f,55).ToArray();
            const int retired=23;
            ledger=DuctDeliveries.Restore(uniqueID,Size.x,Size.z,
                "1:7:11:5:2|23:AO_BlindSmoke:0.5|26:AO_BlindSmoke:0.625");
            var history=graph.CaptureBoundedHistory(uniqueID,20,true,true);
            Need(ledger.KeepGeneralDebt(uniqueID,graph,true,history,20),"coincident map owner");
            // The graph carries have already survived ordinary integer payment.
            graph.GasConc[SmokeSpecies]=new double[graph.NodeCount];
            graph.GasGiveCarry[SmokeSpecies]=new[]{.125d,0d,.625d};
            packed[Cell]=FreeSmokeWord;
            var saved=graph.PreviewBoundedCheckpoint(uniqueID,20,true,ledger,true);
            var cold=new Receiver();
            cold.Ducts=SmokeGraph().RestoreBoundedHistory(uniqueID,20,true,saved.History,true);
            cold.ledger=DuctDeliveries.Restore(uniqueID,11,5,saved.Delivery);
            Need(cold.ledger.KeepGeneralDebt(uniqueID,cold.Ducts,true,saved.History,20),
                "coincident checkpoint map owner");
            cold.packed[Cell]=FreeSmokeWord;
            // Both the continuing and restored owner must retain all accepted
            // units while blocked, then pay precisely one unit on reopening.
            mask[Cell]=0;
            RepayMapDeliveries(ledger,mask,general:true);
            cold.RepayMapDeliveries(cold.ledger,mask,general:true);
            Need(packed[Cell]==FreeSmokeWord && cold.packed[Cell]==FreeSmokeWord &&
                ledger.Due(Cell,SmokeSpecies)==1.25d && cold.ledger.Due(Cell,SmokeSpecies)==1.25d &&
                graph.GasGiveCarry[SmokeSpecies][2]==0d &&
                graph.GasGiveCarry[SmokeSpecies][0]==.125d && ledger.Due(retired,SmokeSpecies)==.5d,
                "blocked coalescence conserves accepted original-cell balances");
            mask[Cell]=1;
            RepayMapDeliveries(ledger,mask,general:true);
            cold.RepayMapDeliveries(cold.ledger,mask,general:true);
            RepayMapDeliveries(ledger,mask,general:true);
            cold.RepayMapDeliveries(cold.ledger,mask,general:true);
            Need(packed[Cell]==0xa0b0c0fbu && cold.packed[Cell]==packed[Cell] &&
                ledger.Due(Cell,SmokeSpecies)==.25d && cold.ledger.Due(Cell,SmokeSpecies)==.25d &&
                ledger.Due(retired,SmokeSpecies)==.5d && cold.ledger.Due(retired,SmokeSpecies)==.5d &&
                graph.GasGiveCarry[SmokeSpecies][0]==.125d && cold.ledger.Due(24,SmokeSpecies)==.125d,
                "coincident live and cold one-unit receipt and no duplicate payment");
            Console.WriteLine("PASS coincident general bridge residue live/cold, blocked receiver, retired debt");
        }

        void PayMapScalar()
        {
            var mask=new float[55];
            mask[Cell]=1;
            RepayMapDeliveries(ledger,mask);
            Need(ledger.PendingCells(uniqueID,Size.x,Size.z).Length==0,"empty ready map ledger");
            ledger=DuctDeliveries.Restore(uniqueID,Size.x,Size.z,"1:7:11:5:2|26:test:0.03125|26:unavailable:1");
            var state=gases[1];
            var density=state.Density;
            state.Density=null;
            RepayMapDeliveries(ledger,mask);
            Need(ManagedRevision==0 && ledger.Due(Cell,"test")==.03125 && ledger.Due(Cell,"unavailable")==1,
                "unavailable scalar storage is deferred");
            state.Density=density;
            RepayMapDeliveries(ledger,mask);
            RepayMapDeliveries(ledger,mask);
            Need(ManagedRevision==1 && density[Cell]==.03125f && ledger.Due(Cell,"test")==0 && ledger.Due(Cell,"unavailable")==1,
                "representable managed payment clears once independently of unknown species");
            var loaded=Reload();
            loaded.RepayMapDeliveries(loaded.ledger,mask);
            Need(loaded.gases[1].Density[Cell]==.03125f && loaded.ManagedRevision==0 &&
                loaded.ledger.Due(Cell,"test")==0 && loaded.ledger.Due(Cell,"unavailable")==1,"paid and deferred scalar reload");

            var failed=DuctDeliveries.Restore(uniqueID,Size.x,Size.z,"1:7:11:5:1|26:test:0.03125");
            RejectPayment(()=>failed.Pay(uniqueID,Cell,"test",true,false,255,()=>0f,_=>
            {
                RejectPayment(()=>failed.PendingCells(uniqueID,Size.x,Size.z),"pending cells during payment");
                throw new InvalidOperationException("injected receiver failure");
            }),"receiver failure");
            RejectPayment(()=>failed.PendingCells(uniqueID,Size.x,Size.z),"pending cells after receiver failure");
            Console.WriteLine("PASS map scalar receipt, unavailable species and failed ledger scope");
        }

        static DuctNetwork SmokeGraph(int receiverId=12)
        {
            return new DuctNetwork(11,5,new[]{24,25,Cell},new[]{
                new DuctNetwork.GrilleSpec{Id=10,Duct=24,Port=24,Floor=true},
                new DuctNetwork.GrilleSpec{Id=11,Duct=25,Port=25,Floor=true},
                new DuctNetwork.GrilleSpec{Id=receiverId,Duct=Cell,Port=Cell,Floor=true}},
                new DuctNetwork.FanSpec[0]);
        }

        static DuctGasStep SmokeStep(DuctNetwork net,double otherReceiverQ,double originalReceiverQ)
        {
            return new DuctGasStep { GrilleQ=new[]{.625,otherReceiverQ,originalReceiverQ},
                ChainQ=new double[net.ChainCount], Amount=net.NodeAmount,
                PortAbs=new[]{DuctNetwork.Pstd,DuctNetwork.Pstd,DuctNetwork.Pstd}, Dt=.2, Substeps=1 };
        }

        static Dictionary<string,(double[] row,double[] values)> SnapshotGasRows(Dictionary<string,double[]> store)
        {
            return store.ToDictionary(pair=>pair.Key,pair=>(pair.Value,(double[])pair.Value.Clone()));
        }

        static void RequireGasRows(Dictionary<string,double[]> store,Dictionary<string,(double[] row,double[] values)> before)
        {
            Need(store.Count==before.Count && before.All(pair=>store.TryGetValue(pair.Key,out var row) &&
                ReferenceEquals(row,pair.Value.row) && row.SequenceEqual(pair.Value.values)),
                "restored gas dictionary has exactly its original rows, references and values");
        }

        void GeneralBlockedReceiver(bool donorBlocked)
        {
            var net=Ducts=SmokeGraph();
            var step=SmokeStep(net,0,-.625);
            var mask=Enumerable.Repeat(1f,NumGridCells).ToArray();
            packed[24]=100u<<8;
            packed[Cell]=0xa0b00007u;
            uint priorDonor=packed[24],priorReceiver=packed[Cell];
            mask[donorBlocked?24:Cell]=0f;
            net.PendingGas.Add(step);
            ApplyBoundedDuctGas(net,mask,general:true);
            Need(net.PendingGas.Count==0 && ReferenceEquals(net.GasAmountRef,step.Amount),"general blocked drain receipt");
            if(donorBlocked)
            {
                Need(packed[24]==priorDonor && packed[Cell]==priorReceiver &&
                    (!net.GasGiveCarry.TryGetValue("toxic",out var gives) || gives.All(v=>v==0)),
                    "blocked donor cannot accept new withdrawal");
            }
            else
            {
                double due=net.GasGiveCarry["toxic"][2];
                Need(packed[Cell]==priorReceiver && ReadGasDensity(gases[0],24)==98 && due>1.99 && due<2,
                    "blocked receiver keeps accepted credit at original port");
                RepaySettledGives(net,mask);
                Need(packed[Cell]==priorReceiver && net.GasGiveCarry["toxic"][2]==due,"blocked debt cannot be paid");
                mask[Cell]=1f;
                RepaySettledGives(net,mask); RepaySettledGives(net,mask);
                Need(ReadGasDensity(gases[0],Cell)==1 && net.GasGiveCarry["toxic"][2]==due-1 &&
                    (packed[Cell]&0xffff00ffu)==(priorReceiver&0xffff00ffu),"reopened receiver pays once, preserves siblings and fraction");
            }
            Console.WriteLine("PASS general blocked "+(donorBlocked?"donor":"receiver")+" collection and original-cell repayment");
        }

        void BoundedDrain(int failAfterWrites=0,bool failRestore=false,bool legacy=false,float? originalReceiverMask=null,bool foreignQueue=false)
        {
            var net=Ducts=SmokeGraph();
            var step=SmokeStep(net,-.625,0);
            net.PendingGas.Add(step);
            var originalQueue=net.PendingGas;
            var payloadRows=new[]{step.GrilleQ,step.ChainQ,step.Amount,step.PortAbs};
            var payloadValues=payloadRows.Select(row=>(double[])row.Clone()).ToArray();
            var priorAmount=net.GasAmountRef=step.Amount.Select(amount=>amount*.8).ToArray();
            var priorAmountValues=(double[])priorAmount.Clone();
            net.GasConc["toxic"]=Enumerable.Repeat(3d,net.NodeCount).ToArray();
            net.GasTakeCarry["toxic"]=new[]{.125,0d,.25};
            net.GasGiveCarry["toxic"]=new[]{0d,.125,.25};
            // Smoke has no donor. Its old carry will write only in the settled-payment pass.
            net.GasGiveCarry[SmokeSpecies]=new[]{0d,0d,R07Carry};
            var concentration=SnapshotGasRows(net.GasConc);
            var takes=SnapshotGasRows(net.GasTakeCarry);
            var gives=SnapshotGasRows(net.GasGiveCarry);
            const int donor=24,receiver=25,priorRevision=7;
            packed[donor]=0xa0b06400u;
            packed[receiver]=0x12340a67u;
            packed[Cell]=FreeSmokeWord;
            var originalWords=(uint[])packed.Clone();
            var density=gases[1].Density;
            density[donor]=40f;
            density[receiver]=10f;
            density[Cell]=.125f;
            density[12]=7.5f;
            var priorDensity=(float[])density.Clone();
            ManagedRevision=priorRevision;

            var foreign=new DuctGasStep();
            var writeFailure=new InvalidOperationException("injected dirty notification after gas write");
            var restoreFailure=new IOException("injected raw gas word restore failure");
            var mask=Enumerable.Repeat(1f,NumGridCells).ToArray();
            if(originalReceiverMask.HasValue) mask[Cell]=originalReceiverMask.Value;
            uint writtenDonor=0;
            observeDirtyCell=cell=>
            {
                if(dirty!=failAfterWrites) return;
                Need(net.PendingGas.Count==0 && net.GasAmountRef==step.Amount &&
                    packed[donor]==0xa0b06200u && !net.GasConc["toxic"].SequenceEqual(concentration["toxic"].values),
                    "injection follows a real debit, amount installation and concentration mutation");
                if(failAfterWrites==1)
                    Need(cell==donor && packed[receiver]==originalWords[receiver],"first-write failure precedes credit");
                if(failAfterWrites==2)
                    Need(cell==receiver && packed[receiver]!=originalWords[receiver],"second-write failure follows a real credit");
                if(failAfterWrites==3)
                    Need(cell==Cell && packed[Cell]==FourPaidSmokeWord && ManagedRevision>priorRevision &&
                        density[donor]<priorDensity[donor] && density[receiver]>priorDensity[receiver] &&
                        net.GasConc.ContainsKey("test") && net.GasTakeCarry.ContainsKey("test") &&
                        net.GasGiveCarry.ContainsKey("test"),"settled payment failure follows managed writes and new gas rows");
                writtenDonor=packed[donor];
                if(foreignQueue) net.PendingGas.Add(foreign);
                if(failRestore) beforeRawWrite=i=> { if(i==donor) throw restoreFailure; };
                throw writeFailure;
            };

            Exception caught=null;
            try
            {
                if(legacy) ApplyPendingDuctGas();
                else ApplyBoundedDuctGas(net,mask);
            }
            catch(Exception error) { caught=error; }
            if(failAfterWrites==0 && !originalReceiverMask.HasValue)
            {
                Need(caught==null && net.PendingGas.Count==0 && net.GasAmountRef==step.Amount &&
                    packed[donor]==0xa0b06200u && packed[receiver]!=originalWords[receiver] && packed[Cell]==FourPaidSmokeWord &&
                    net.GasGiveCarry[SmokeSpecies][2]==R07Carry-4 && ManagedRevision>priorRevision && density[receiver]>priorDensity[receiver],
                    "fresh bounded drain consumes once and pays old carry");
                return;
            }
            if(originalReceiverMask.HasValue)
                Need(caught is InvalidOperationException && dirty==0,"invalid zero-flow receiver is rejected before any write");
            else if(foreignQueue)
                Need(caught is AggregateException conflict && ReferenceEquals(conflict.InnerExceptions[0],writeFailure) &&
                    conflict.InnerExceptions[1].Message.Contains("queue changed"),"foreign entry blocks exact restoration");
            else if(failRestore)
                Need(caught is AggregateException aggregate && aggregate.InnerExceptions.Count==2 &&
                    ReferenceEquals(aggregate.InnerExceptions[0],writeFailure) && ReferenceEquals(aggregate.InnerExceptions[1],restoreFailure),
                    "failed rollback reports the original cause and the restoration failure");
            else Need(ReferenceEquals(caught,writeFailure),"drain preserves the injected first cause");
            if(legacy)
            {
                Need(net.PendingGas.Count==0 && net.GasAmountRef==step.Amount && packed[donor]!=originalWords[donor],
                    "legacy failure evidence retains the debit after the queue was removed");
                return;
            }

            // Each failure ends at the receiver boundary. The original step is retained as evidence.
            Need(ReferenceEquals(net.PendingGas,originalQueue) && net.PendingGas.Count==1 && net.PendingGas[0]==(foreignQueue ? foreign : step) &&
                net.GasAmountRef==priorAmount && priorAmount.SequenceEqual(priorAmountValues) && ductStepsScratch.Count==0,
                "original amount, complete queue and scratch ownership restored");
            Need(new[]{step.GrilleQ,step.ChainQ,step.Amount,step.PortAbs}.Select((row,i)=>
                row==payloadRows[i] && row.SequenceEqual(payloadValues[i])).All(same=>same) &&
                step.Dt==.2 && step.Substeps==1 && step.SkyQ==null,"retained queue payload is unchanged");
            RequireGasRows(net.GasConc,concentration);
            RequireGasRows(net.GasTakeCarry,takes);
            RequireGasRows(net.GasGiveCarry,gives);
            if(failRestore) originalWords[donor]=writtenDonor;
            Need(packed.SequenceEqual(originalWords),"full packed words restored, including sibling bytes and remaining independent cells");
            Need(gases[1].Density==density && density.SequenceEqual(priorDensity) && ManagedRevision==priorRevision,
                "managed density and revision restored");
        }

        void EditedReceiver()
        {
            var net=Ducts=SmokeGraph();
            var cycle=new BoundedDuctCycle(net);
            var step=SmokeStep(net,0,-.625);
            net.Recorded=true;
            net.LastDt=step.Dt;
            net.FPerQ=2;
            for(int i=0;i<net.GrilleQ.Length;i++)
            {
                net.GrilleQ[i]=step.GrilleQ[i];
                net.FRecorded[i]=step.GrilleQ[i]*net.FPerQ;
            }
            step.Amount=(double[])net.NodeAmount.Clone();
            WriteGasDensity(gases[Smoke],24,100);
            packed[Cell]=FreeSmokeWord;
            cycle.Enqueue(net,step);
            // A later closed command must not undo this published transfer.
            net.GrilleOpening[2]=0;
            cycle.RequireQueued(net,Ducts,true);
            ApplyPendingDuctGas();
            cycle.Complete(net,Ducts);
            double remaining=net.GasGiveCarry[SmokeSpecies][2];
            Need(ReadGasDensity(gases[Smoke],24)==98 && packed[Cell]==FreeSmokeWord+1 &&
                remaining>0 && remaining<1 && net.GasAmountRef==step.Amount,"old command gas receipt");
            ApplyPendingDuctGas();
            Need(ReadGasDensity(gases[Smoke],24)==98 && packed[Cell]==FreeSmokeWord+1 &&
                remaining==net.GasGiveCarry[SmokeSpecies][2] && net.PendingGas.Count==0,"duplicate old command");
            Console.WriteLine($"PASS original cell after later closure, paid once, retained {remaining:R}");
        }

        void NativeR07Carry()
        {
            var net=SmokeGraph();
            net.GasGiveCarry[SmokeSpecies]=new[]{0d,0,R07Carry};
            packed[Cell]=FreeSmokeWord;
            Need(net.PendingGas.Count==0 && ledger.Due(Cell,SmokeSpecies)==0 && dirty==0,
                "unserved original carry awaiting a gas action");

            var step=SmokeStep(net,-.625,0);
            MoveDuctGas(net,gases[Smoke],step);
            Need(net.PendingGas.Count==0 && !net.GasConc.ContainsKey(SmokeSpecies)
                && net.GasTakeCarry[SmokeSpecies][0]==0 && ductSrc[0]==0 && ductOut[2]==0
                && packed[Cell]==FreeSmokeWord && net.GasGiveCarry[SmokeSpecies][2]==R07Carry && dirty==0,
                "native idle species does not service the give carry");

            WriteGasDensity(gases[Smoke],24,100);
            MoveDuctGas(net,gases[Smoke],step);
            Need(step.GrilleQ[2]==0 && ductOut[2]==0 && ReadGasDensity(gases[Smoke],24)==98
                && ReadGasDensity(gases[Smoke],25)==1 && ductOut[1]>0
                && packed[Cell]==FourPaidSmokeWord && net.GasGiveCarry[SmokeSpecies][2]==R07Carry-4,
                "native active sister transfer can pay existing carry at zero receiver flow");
            Console.WriteLine("PASS R07 native idle carry and active sister payment at zero receiver flow");
        }

        void BoundedManagedGiveThreshold()
        {
            var state=gases[1];
            state.Def.maxDensity=255f;
            Array.Clear(state.Density,0,state.Density.Length);
            ManagedRevision=0;

            DuctNetwork MakeNetwork()
            {
                var graph=Ducts=SmokeGraph();
                graph.GasGiveCarry["test"]=new double[3];
                WriteGasDensity(state,24,10f);
                return graph;
            }
            DuctGasStep Step(DuctNetwork graph,double flow) => new DuctGasStep {
                GrilleQ=new[]{flow,0d,-flow}, ChainQ=new double[graph.ChainCount],
                Amount=graph.NodeAmount, PortAbs=new[]{DuctNetwork.Pstd,DuctNetwork.Pstd,DuctNetwork.Pstd},
                Dt=.2, Substeps=1 };
            void DrainBounded(DuctNetwork graph,DuctGasStep pending)
            {
                graph.PendingGas.Add(pending);
                ApplyBoundedDuctGas(graph,Enumerable.Repeat(1f,NumGridCells).ToArray());
            }

            var net=MakeNetwork();
            var step=Step(net,.0015);
            MoveDuctGas(net,state,step,boundedRecovery:true);
            double first=ductOut[2];
            Need(first>0 && first<.001 && state.Density[Cell]==0 &&
                net.GasGiveCarry["test"][2]==first,
                "bounded fresh give below managed save threshold stays with original port carry");

            // The next accepted offer is accumulated against that same port.
            WriteGasDensity(state,24,10f);
            step=Step(net,.0015);
            MoveDuctGas(net,state,step,boundedRecovery:true);
            double second=ductOut[2], paid=state.Density[Cell];
            double total=first+second;
            Need(second>0 && paid>.001f && net.GasGiveCarry["test"][2]>=0 &&
                Math.Abs(paid+net.GasGiveCarry["test"][2]-total)<1e-12,
                "crossing the managed save threshold pays only its actual float delta");

            // Existing durable gas accepts small additions; capacity clipping
            // retains the part that the representable destination cannot take.
            Array.Clear(state.Density,0,state.Density.Length);
            var above=MakeNetwork();
            WriteGasDensity(state,Cell,.01f);
            step=Step(above,.0002);
            MoveDuctGas(above,state,step,boundedRecovery:true);
            double small=ductOut[2], tinyPaid=(double)state.Density[Cell]-.01f;
            Need(small>0 && small<.001 && tinyPaid>0 &&
                above.GasGiveCarry["test"][2]>=0 &&
                Math.Abs(tinyPaid+above.GasGiveCarry["test"][2]-small)<1e-12,
                "small managed addition to a durable receiver is measured once");

            Array.Clear(state.Density,0,state.Density.Length);
            var capped=MakeNetwork();
            WriteGasDensity(state,Cell,254.9995f);
            double capBefore=state.Density[Cell];
            step=Step(capped,.004);
            MoveDuctGas(capped,state,step,boundedRecovery:true);
            double offered=ductOut[2], capPaid=(double)state.Density[Cell]-capBefore;
            double capCarry=capped.GasGiveCarry["test"][2];
            Need(state.Density[Cell]<=255f && capPaid>0 && capCarry>0 &&
                Math.Abs(capPaid+capCarry-offered)<1e-10,
                "managed capacity clipping retains the unrepresentable remainder");

            Array.Clear(state.Density,0,state.Density.Length);
            var legacy=MakeNetwork();
            step=Step(legacy,.0015);
            MoveDuctGas(legacy,state,step);
            Need(state.Density[Cell]>0 && state.Density[Cell]<=.001f &&
                legacy.GasGiveCarry["test"][2]==0,
                "default transport retains its prior small-give behavior");

            Array.Clear(state.Density,0,state.Density.Length);
            var pipeline=MakeNetwork();
            var queued=Step(pipeline,.0015);
            DrainBounded(pipeline,queued);
            Need(state.Density[Cell]==0 && pipeline.GasGiveCarry["test"][2]>0 &&
                pipeline.GasGiveCarry["test"][2]<.001,
                "bounded drain path retains a fresh sub-threshold managed give");

            // MoveDuctGas takes all positive-flow cells before its output loop.
            // A newly paid receiver cannot be sourced again in the same step;
            // a later reversed step is a separate existing save-threshold rule.
            Console.WriteLine("PASS bounded managed fresh gives retain ≤0.001, accumulate, and debit actual representable deltas");
        }

        void PayIdleCarry()
        {
            var net=Ducts=SmokeGraph();
            var mask=new float[55];
            var smoke=net.GasGiveCarry[SmokeSpecies]=new[]{0d,0,R07Carry};
            var scalar=net.GasGiveCarry["test"]=new[]{0d,0,.03125};
            packed[Cell]=FreeSmokeWord;
            mask[Cell]=1;
            void Reject(DuctNetwork graph)
            {
                bool rejected=false;
                try { RepaySettledGives(graph,mask); }
                catch(InvalidOperationException) { rejected=true; }
                Need(rejected && dirty==0 && ManagedRevision==0 && smoke[2]==R07Carry &&
                    scalar[2]==.03125 && packed[Cell]==FreeSmokeWord,"unsettled idle payment");
            }
            Reject(SmokeGraph());
            smoke[0]=double.NaN;
            Reject(net);
            smoke[0]=0;
            Need(DuctDeliveries.PaymentTarget(2,250,true,float.PositiveInfinity)==250,"invalid bridge cap");
            scheduledGasTask=new object();
            Reject(net);
            scheduledGasTask=null;
            net.PendingGas.Add(new DuctGasStep());
            Reject(net);
            net.PendingGas.Clear();
            net.Prepared=true;
            Reject(net);
            net.Prepared=false;
            mask[Cell]=0;
            RepaySettledGives(net,mask);
            Need(dirty==0 && ManagedRevision==0 && smoke[2]==R07Carry && scalar[2]==.03125,"blocked air cell");
            mask[Cell]=1;
            net.GrilleOpening[2]=0;
            packed[Cell]=FullSmokeWord;
            RepaySettledGives(net,mask);
            Need(dirty==0 && smoke[2]==R07Carry && ManagedRevision==1 &&
                gases[1].Density[Cell]==.03125f && scalar[2]==0,"saturated and managed receivers");
            packed[Cell]=FreeSmokeWord;
            RepaySettledGives(net,mask);
            RepaySettledGives(net,mask);
            Need(packed[Cell]==FourPaidSmokeWord && dirty==1 && ManagedRevision==1 &&
                smoke[2]==R07Carry-4 && net.GasTakeCarry.Count==0 && net.GasConc.Count==0,"one idle payment");
            Need(ledger.Collect(7,net,true),"idle remainder handoff");
            var loaded=Reload();
            Need(loaded.Pay(Smoke)==0 && loaded.packed[Cell]==FourPaidSmokeWord &&
                loaded.ledger.Due(Cell,SmokeSpecies)==R07Carry-4 && loaded.gases[1].Density[Cell]==.03125,
                "idle receipt persisted without replay");
            Console.WriteLine("PASS idle payment, saturated, blocked, closed, busy, repeat and Scribe");
        }

        void ReplaceSettledGrille()
        {
            // #288's measured debt and unused request on the four-port line.
            const double due=5.50534335050131, unused=.30703600630120487;
            var old=Ducts=Line();
            var ports=(DuctNetwork.GrilleSpec[])old.Grilles.Clone();
            ports[1].Id=42660;
            var next=new DuctNetwork(11,5,Enumerable.Range(24,7).ToArray(),ports,old.Fans);
            old.GasTakeCarry[SmokeSpecies]=new[]{.125,unused,.375,.5};
            old.GasGiveCarry[SmokeSpecies]=new[]{.25,due,.0625,.125};
            old.GasConc[SmokeSpecies]=new double[old.NodeCount];
            packed[Cell]=FullSmokeWord;
            var mask=Enumerable.Repeat(1f,55).ToArray();
            Need(ledger.Collect(uniqueID,old,true),"replacement handoff");
            old.GrilleOpening[1]=0f;
            next.GrilleOpening[1]=1f;
            old.StageBoundedSingleGrilleReplacement(next,Cell,1f,true);
            var other=new DuctDeliveries(uniqueID,11,5);
            RejectPayment(()=>other.AcceptReceiverReplacement(uniqueID,old,next,true),"foreign ledger");
            RejectPayment(()=>ledger.AcceptReceiverReplacement(uniqueID,old,next,false),"busy publication");
            RejectPayment(()=>ledger.AcceptReceiverReplacement(8,old,next,true),"cross-map publication");
            old.PendingGas.Add(new DuctGasStep());
            RejectPayment(()=>ledger.AcceptReceiverReplacement(uniqueID,old,next,true),"late queued step");
            Need(old.BoundedOwnsTransport && !next.BoundedOwnsTransport &&
                !ledger.CanServiceAlongside(next) && ledger.Due(Cell,SmokeSpecies)==due &&
                old.GasTakeCarry[SmokeSpecies][1]==unused && packed[Cell]==FullSmokeWord,
                "failed publication preserves owner and balances");
            old.PendingGas.Clear();
            old.GasGiveCarry[SmokeSpecies]=new[]{0d,.25,0,0};
            RejectPayment(()=>ledger.AcceptReceiverReplacement(uniqueID,old,next,true),"late old give");
            Need(old.BoundedOwnsTransport && old.GasGiveCarry[SmokeSpecies][1]==.25 &&
                ledger.Due(Cell,SmokeSpecies)==due,"uncollected late give preserved");
            // Remove the synthetic conflict. A real pending offer would need collection.
            old.GasGiveCarry.Clear();
            ledger.AcceptReceiverReplacement(uniqueID,old,next,true);
            Ducts=next;
            string history=next.CaptureBoundedHistory(uniqueID,17,true);
            var copy=DuctDeliveries.Restore(uniqueID,11,5,ledger.Capture());
            Need(!copy.ReturnToSurvivors(uniqueID,next,true,history,17) && copy.Due(Cell,SmokeSpecies)==due,
                "even a matching live replacement cannot regain the old debt");
            Need(ledger.CanServiceAlongside(next) && old.BoundedTransportRetired && next.GrilleOpening[1]==1f &&
                next.GasTakeCarry[SmokeSpecies].SequenceEqual(new[]{.125,0,.375,.5}) &&
                next.GasGiveCarry.Count==0 && !ledger.ReturnToSurvivors(uniqueID,next,true,history,17),
                "surviving requests only, old gas remains map-owned");
            RejectPayment(()=>ledger.AcceptReceiverReplacement(uniqueID,old,next,true),"repeat swap");
            RejectPayment(()=>RepayMapDeliveries(other,mask),"mismatched replacement ledger");
            RepayMapDeliveries(ledger,mask);
            packed[Cell]=FreeSmokeWord;
            mask[Cell]=0;
            RepayMapDeliveries(ledger,mask);
            mask[Cell]=1;
            next.PendingGas.Add(new DuctGasStep());
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"busy replacement");
            next.PendingGas.Clear();
            next.GasGiveCarry[SmokeSpecies]=new[]{0d,.25,0,0};
            RejectPayment(()=>RepayMapDeliveries(ledger,mask),"uncollected successor offers");
            Need(dirty==0 && packed[Cell]==FreeSmokeWord && ledger.Due(Cell,SmokeSpecies)==due,
                "full, blocked and busy destinations cannot debit");
            Need(ledger.Collect(uniqueID,next,true),"new offer collected");
            RepayMapDeliveries(ledger,mask);
            RepayMapDeliveries(ledger,mask);
            Need(packed[Cell]==FullSmokeWord && dirty==1 && ledger.Due(Cell,SmokeSpecies)==due+.25-5 &&
                ledger.Due(24,SmokeSpecies)==.25 && next.GasTakeCarry[SmokeSpecies][1]==0 &&
                next.GasGiveCarry.Count==0,"replacement original-cell payment exactly once");
            Console.WriteLine("PASS same-port replacement, measured request retired and five units paid once");
        }

        void RetireR07Carry()
        {
            var old=SmokeGraph();
            old.GasGiveCarry[SmokeSpecies]=new[]{0d,0,R07Carry};
            packed[Cell]=FullSmokeWord;
            Need(!ledger.Collect(7,old,false) && !ledger.Collect(8,old,true)
                && ledger.Due(Cell,SmokeSpecies)==0 && old.GasGiveCarry[SmokeSpecies][2]==R07Carry,
                "unsettled or wrong-map collection leaves original ownership");
            old.PendingGas.Add(new DuctGasStep());
            Need(!ledger.Collect(7,old,true) && old.GasGiveCarry[SmokeSpecies][2]==R07Carry,
                "a queued batch still owns its carry");
            old.PendingGas.Clear();
            Need(ledger.Collect(7,old,true) && old.GasGiveCarry.Count==0
                && ledger.Collect(7,old,true) && ledger.Due(Cell,SmokeSpecies)==R07Carry,
                "settled give moves to the original cell once");

            var loaded=Reload();
            Need(loaded.Pay(Smoke)==0 && loaded.packed[Cell]==FullSmokeWord && loaded.dirty==0
                && loaded.ledger.Due(Cell,SmokeSpecies)==R07Carry,"full receiver retains the carry after reload");
            loaded.WriteGasDensity(loaded.gases[Smoke],Cell,250);
            int dirtyAfterOpening=loaded.dirty;
            Need(loaded.Pay(Smoke,open:false)==0 && loaded.Pay(Smoke,owner:8)==0 && loaded.Pay(Smoke,cell:25)==0
                && loaded.packed[Cell]==FreeSmokeWord && loaded.dirty==dirtyAfterOpening
                && loaded.ledger.Due(Cell,SmokeSpecies)==R07Carry,"blocked, wrong-map and wrong-cell refusal");
            Need(loaded.Pay(Smoke)==4 && loaded.packed[Cell]==FourPaidSmokeWord
                && loaded.dirty==dirtyAfterOpening+1 && loaded.Pay(Smoke)==0 && loaded.dirty==dirtyAfterOpening+1
                && loaded.ledger.Due(Cell,SmokeSpecies)==R07Carry-4,"one exact four-unit bridge payment");

            var again=loaded.Reload();
            Need(again.packed[Cell]==FourPaidSmokeWord && again.ledger.Due(Cell,SmokeSpecies)==R07Carry-4
                && again.Pay(Smoke)==0 && again.dirty==0,"fractional residue cannot replay after reload");
            var replacement=SmokeGraph(receiverId:22);
            again.WriteGasDensity(again.gases[Smoke],24,100);
            again.MoveDuctGas(replacement,again.gases[Smoke],SmokeStep(replacement,-.46875,-.15625));
            double future=replacement.GasGiveCarry[SmokeSpecies][2];
            Need(future>.49 && future<.5 && again.packed[Cell]==FourPaidSmokeWord
                && again.ledger.Collect(7,replacement,true) && replacement.GasGiveCarry.Count==0
                && again.ledger.Due(Cell,SmokeSpecies)==R07Carry-4+future,
                "native fractional offer merges at the original cell across device IDs");
            double residue=again.ledger.Due(Cell,SmokeSpecies)-1;
            Need(again.Pay(Smoke)==1 && again.packed[Cell]==FullSmokeWord && residue>0
                && again.ledger.Due(Cell,SmokeSpecies)==residue,"accumulated fraction pays one unit");

            // A later simulated offer completes the final unit. The unrelated
            // sister carry from the native step remains in the map ledger.
            var final=SmokeGraph(receiverId:32);
            final.GasGiveCarry[SmokeSpecies]=new[]{0d,0,1-residue};
            Need(again.ledger.Collect(7,final,true) && again.ledger.Due(Cell,SmokeSpecies)==1,
                "future offers complete exactly one remaining unit");
            again.WriteGasDensity(again.gases[Smoke],Cell,254);
            Need(again.Pay(Smoke)==1 && again.ledger.Due(Cell,SmokeSpecies)==0
                && again.ledger.Due(25,SmokeSpecies)>0 && again.packed[Cell]==FullSmokeWord,
                "original cell retired independently of sister debt");
            var retired=again.Reload();
            Need(retired.Pay(Smoke)==0 && retired.dirty==0 && retired.ledger.Due(Cell,SmokeSpecies)==0
                && retired.ledger.Due(25,SmokeSpecies)>0 && retired.packed[Cell]==FullSmokeWord,
                "retired original debt remains absent after reload");
            Console.WriteLine($"PASS R07 detached original-cell delivery: paid 4, retained {R07Carry-4:R}, then accumulated and retired");
        }

        internal void Test()
        {
            new Receiver().CheckCheckpointSpecies();
            new Receiver().CheckRestoredRelease(5);
            new Receiver().CheckRestoredRelease(6);
            Console.WriteLine("PASS checkpoint species limit, idle carry pruning and fully paid restored balance");
            new Receiver().DrainAndRemove(false);
            new Receiver().DrainAndRemove(true);
            new Receiver().PayMapScalar();
            new Receiver().PayGeneralMapDebt();
            new Receiver().PayCoincidentGeneralResidue();
            new Receiver().PayEmptyGeneralMapDebt();
            new Receiver().DepositAtHandoff();
            new Receiver().EditedReceiver();
            new Receiver().NativeR07Carry();
            new Receiver().BoundedManagedGiveThreshold();
            new Receiver().PayIdleCarry();
            new Receiver().RetireR07Carry();
            new Receiver().ReplaceSettledGrille();
            new Receiver().GeneralBlockedReceiver(false);
            new Receiver().GeneralBlockedReceiver(true);
            new Receiver().BoundedDrain();
            new Receiver().BoundedDrain(failAfterWrites:1);
            new Receiver().BoundedDrain(failAfterWrites:2);
            new Receiver().BoundedDrain(failAfterWrites:3);
            new Receiver().BoundedDrain(failAfterWrites:3,failRestore:true);
            new Receiver().BoundedDrain(failAfterWrites:1,legacy:true);
            new Receiver().BoundedDrain(failAfterWrites:1,foreignQueue:true);
            new Receiver().BoundedDrain(originalReceiverMask:0);
            new Receiver().BoundedDrain(originalReceiverMask:float.NaN);
            Console.WriteLine("PASS bounded drain restores packed and managed gas, original queue and graph state at debit, credit and settled payment");
            // Existing reload precision is a separate baseline from changing
            // a live trajectory merely by requesting a save.
            float[] pressure={0,50,200};
            var encoded=AtmosphereOverhaul.RimWorld.AtmosphereScribeUtility.EncodeInt16(
                pressure,-303975,303975);
            AtmosphereOverhaul.RimWorld.AtmosphereScribeUtility.DecodeInt16(
                encoded,pressure,-303975,303975);
            Console.WriteLine("Legacy pressure round trip for 0,50,200 Pa: "+string.Join(",",pressure));
            var g=Line();
            g.GasGiveCarry["toxic"]=new[]{0d,1.75,0,0};
            g.GasGiveCarry["test"]=new[]{0d,.03125,0,0};
            packed[Cell]=0xa0b0fe07;
            Need(ledger.Collect(7,g,true),"map ownership");
            var a=Reload();
            Need(a.Pay(0)==1 && a.packed[Cell]==0xa0b0ff07 && a.dirty==1,"packed channel");
            Need(a.Pay(1)==.03125 && a.ManagedRevision==1,"managed write");
            var b=a.Reload();
            Need(b.ledger.Due(Cell,"toxic")==.75 && b.packed[Cell]==0xa0b0ff07 &&
                b.gases[1].Density[Cell]==.03125 && b.Pay(0)==0 && b.Pay(1)==0,"saved destination");
            Console.WriteLine("PASS AO packed accessors, sibling bytes, managed gas Scribe and ledger reload");
        }
    }

    static void OldMap()
    {
        if(!File.Exists("legacy.xml")) return;
        string text="sentinel";
        try
        {
            Scribe.loader.InitLoading(Path.GetFullPath("legacy.xml"));
            Scribe_Values.Look(ref text,"aoDuctDelivery");
            Need(text==null && DuctDeliveries.Restore(0,250,250,text).Capture()=="1:0:250:250:0",
                "legacy map must begin empty");
            Console.WriteLine("PASS existing B v4 component through Scribe LoadingVars");
        }
        finally { Scribe.ForceStop(); }
    }
}

// No live diagnostic owner in this probe.
namespace AtmosphereOverhaul.RimWorld
{
    sealed class AtmosphereMapComponent
    {
        public static AtmosphereMapComponent B07bGasAuditOwner(object manager) => null;
        public static AtmosphereMapComponent B10DeliveryOwner(object manager) => null;
        internal static class BoundedDelivery { internal const string Species="AO_BlindSmoke"; }
        public void BeginDrain(params object[] args) => throw new NotSupportedException();
        public void EndDrain(params object[] args) => throw new NotSupportedException();
        public void BeginTracer(object net,object step,bool bridge,float cap,double[] takes,double[] gives,
            Func<int,float> read,Action<int,float> write) => throw new NotSupportedException();
        public void BeginGives(params object[] args) => throw new NotSupportedException();
        public void RecordTake(params object[] args) => throw new NotSupportedException();
        public void RecordGive(params object[] args) => throw new NotSupportedException();
        public void FinishTracer(params object[] args) => throw new NotSupportedException();
        public void B07bAuditDrain(params object[] args) => throw new NotSupportedException();
        public bool B09TracerArmed => false;
        public bool B09TracerSeedPending => false;
        public bool B09TracerRepeat => false;
        public void B09TracerSeedOnce(object step) => throw new NotSupportedException();
        public void B09TracerReceipt(params object[] args) => throw new NotSupportedException();
        public void B07bAuditGas(params object[] args) => throw new NotSupportedException();
    }
}
