using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AtmosphereOverhaul.Simulation;

partial class Cases
{
    int nextContinuousSourceId = 1;
    readonly Dictionary<int,float> pendingPointVolumes = new Dictionary<int,float>();
    readonly int partialMapId;
    Cases(int mapId = 7, int width = 2, int height = 1)
    {
        partialMapId = mapId;
        engine = new Engine(width, height);
        pendingTemperatureDeltas = new float[engine.Size];
        pendingMoistureDeltas = new float[engine.Size];
    }
    int partialAnchor => committedTick;
    bool PartialOwnerReady() => !sealedTick.HasValue && reserved.Count == 0 && gas == null;
    float[] incomingMistDeltas, incomingGroundTemperatureDeltas, incomingVelocityXDeltas, incomingVelocityZDeltas,
        incomingPressureDeltas, incomingOxygenDeltas, incomingExplosionVelocityX, incomingExplosionVelocityZ,
        incomingExplosionPressureResidue, incomingMixWeight, incomingMixHeat;

    static AtmosphereSourceRates WindowRates(float heat, float water) =>
        new AtmosphereSourceRates { TemperaturePerTick = heat, MoisturePerTick = water };

    static Cases WindowStart(int mapId = 7)
    {
        var result = new Cases(mapId, width: 4) {
            incomingTemperatureDeltas = new float[4], incomingMoistureDeltas = new float[4]
        };
        result.engine.ObstacleMask[2] = 0f;
        Find.TickManager.TicksGame = 0;
        Find.TickManager.Paused = false;
        Check(result.RegisterContinuousSource(new Thing { Map = result.map, thingIDNumber = 101 },
            "moving-rate", 1, WindowRates(.13f, .07f)) == 1);
        Check(result.RegisterContinuousSource(new Thing { Map = result.map, thingIDNumber = 102 },
            "steady-rate", 1, WindowRates(-.017f, .021f)) == 2);
        Check(result.TryPair(0, .42f, -.16f) && result.Seal(6, interval: PartialInterval));
        result.Deliver();
        return result;
    }

    void WindowInputs(int first, int last)
    {
        Find.TickManager.Paused = false;
        for (int tick = first; tick <= last; tick++)
        {
            Find.TickManager.TicksGame = tick;
            Check(TryPair(tick % 2, .19f - tick * .04f, .017f * tick));
            if (tick == 9)
                Check(UpdateContinuousSource(continuousSources[1].Owner, 1, null, WindowRates(-.27f, .031f)));
        }
    }

    static void SameCommittedFields(Cases reference, Cases restored)
    {
        Check(reference.committedTick == restored.committedTick &&
            reference.engine.heat.Select(Bits).SequenceEqual(restored.engine.heat.Select(Bits)) &&
            reference.engine.water.Select(Bits).SequenceEqual(restored.engine.water.Select(Bits)) &&
            reference.pendingTemperatureDeltas.Select(Bits).SequenceEqual(restored.pendingTemperatureDeltas.Select(Bits)) &&
            reference.pendingMoistureDeltas.Select(Bits).SequenceEqual(restored.pendingMoistureDeltas.Select(Bits)) &&
            reference.continuousSources.Values.Select(s => (s.LastAppliedTick, s.PatchLastAppliedTick, s.LastApplicationDeltaTicks))
                .SequenceEqual(restored.continuousSources.Values.Select(s =>
                    (s.LastAppliedTick, s.PatchLastAppliedTick, s.LastApplicationDeltaTicks))));
    }

    static void CheckPartialWindows()
    {
        CheckPartialWindows(compact: false);
        CheckPartialWindows(compact: true);
        CheckCompactPartialMap();
        CheckPartialOxygen();
        CheckOxygenResiduals();
        string archived=Environment.GetEnvironmentVariable("AO_SOURCES_PAUSED_BRANCH");
        if (!string.IsNullOrEmpty(archived)) CheckArchivedBranch(archived);
        CheckPartialRelease();
        CheckStoppedBranchWindow();
        CheckSignedZeroRates();
    }

    // the registry reloads rates from XML, which drops the sign of
    // zero, while the window stores raw bits. A cooler that stopped at -0 made
    // every reload refuse its own save.
    static void CheckSignedZeroRates()
    {
        var reference = WindowStart();
        Find.TickManager.TicksGame = 7;
        Check(reference.UpdateContinuousSource(reference.continuousSources[2].Owner, 2, null, WindowRates(-0f, -0f)) &&
            Bits(reference.continuousSources[2].RatesPerTick.TemperaturePerTick) == 0 &&
            Bits(reference.continuousSources[2].RatesPerTick.MoisturePerTick) == 0);
        Find.TickManager.TicksGame = 8;
        Find.TickManager.Paused = true;
        byte[] payload = reference.CapturePartialWindow(8);
        Check(payload != null);
        var body = payload.Take(payload.Length - DigestBytes).ToArray();
        int at = -1;
        for (int i = 0; i + 12 <= body.Length; i++)
            if (BitConverter.ToInt32(body, i) == 2 && BitConverter.ToInt32(body, i + 4) == 102 &&
                BitConverter.ToInt32(body, i + 8) == 1) { Check(at < 0); at = i + 20; }
        Check(at > 0 && BitConverter.ToInt32(body, at) == 0 && BitConverter.ToInt32(body, at + 4) == 0);
        Cases Reloaded()
        {
            var c = WindowStart();
            Find.TickManager.TicksGame = 8;
            Find.TickManager.Paused = true;
            c.continuousSources[2].RatesPerTick = WindowRates(0f, 0f);
            return c;
        }
        byte[] Saved(int temperature, int moisture)
        {
            var copy = (byte[])body.Clone();
            BitConverter.GetBytes(temperature).CopyTo(copy, at);
            BitConverter.GetBytes(moisture).CopyTo(copy, at + 4);
            return SealPayload(copy);
        }
        Check(Reloaded().RestorePartialWindow(payload, 8));
        // A save written before the fix holds -0 in the window and +0 in XML.
        Check(Reloaded().RestorePartialWindow(Saved(unchecked((int)0x80000000), unchecked((int)0x80000000)), 8));
        var differs = Reloaded();
        Check(!differs.RestorePartialWindow(Saved(1, 0), 8) && !differs.partialRestored &&
            differs.partialWindowRefusal.StartsWith("continuous source identity or rate"));
        Console.WriteLine("PASS signed zero source rates reload; other rate bits still refused");
    }

    static void CheckArchivedBranch(string path)
    {
        var interval=File.ReadAllBytes(Path.Combine(path,"interval.bin"));
        var oxygen=File.ReadAllBytes(Path.Combine(path,"oxygen.bin"));
        const int tick=901, cell=2323;
        Check(BitConverter.ToInt32(interval)==ResidualMagic && oxygen.Length==62500);
        Cases Restored()
        {
            Find.TickManager.TicksGame=tick;
            Find.TickManager.Paused=true;
            var copy=new Cases(0,250,250) { committedTick=900, incomingTemperatureDeltas=new float[62500],
                incomingMoistureDeltas=new float[62500] };
            oxygen.CopyTo(copy.engine.Oxygen.Read,0);
            copy.engine.Mist=new Engine.Field(oxygen.Length);
            for (int i=0;i<62500;i++) copy.engine.ObstacleMask[i]=(interval[8+28+i/8]>>(i%8))&1;
            var owner=new Thing { Map=copy.map, thingIDNumber=42715, Position=(cell%250,cell/250) };
            Check(copy.RegisterContinuousSource(owner,"b10-partial",cell,WindowRates(.03125f,.015625f))==1);
            Check(copy.RestorePartialWindow(interval,tick,true) && !copy.RestorePartialWindow(interval,tick,true) &&
                copy.CapturePartialWindow(tick,true,true,true).SequenceEqual(interval));
            return copy;
        }
        var late=Restored();
        Find.TickManager.Paused=false;
        Find.TickManager.TicksGame=906;
        Check(late.ReserveInputs() && late.RateCursors().Single()==(1,906,906,5));
        Find.TickManager.TicksGame=912;
        Check(late.ReserveInputs() && late.RateCursors().Single()==(1,912,912,6) &&
            late.engine.Oxygen.Read.SequenceEqual(oxygen));
        Find.TickManager.TicksGame=913;
        Check(late.StageOldest(0));
        var c=Restored();
        // Drive only the linked source drain. No plant, advection or gas step in between.
        // Tick 936 is the next six-tick slot after the archived first sync at 934.
        var expected=(byte[])oxygen.Clone();
        var residual=new float[oxygen.Length];
        Check(c.incomingOxygenDeltas.Count(v=>v!=0)==11305);
        for(int i=0;i<oxygen.Length;i++)
        {
            residual[i]=c.engine.PausedOxygenResidual(i);
            float delta=c.incomingOxygenDeltas[i];
            if(delta==0) continue;
            float value=Math.Clamp(oxygen[i]+residual[i]+delta,0f,100f);
            expected[i]=(byte)Math.Round(value,MidpointRounding.ToEven);
            residual[i]=value-expected[i];
        }
        Find.TickManager.Paused=false;
        foreach(int launch in new[]{906,936,942})
        {
            Array.Clear(c.pendingTemperatureDeltas);
            Array.Clear(c.pendingMoistureDeltas);
            c.LaunchWind(launch).Apply(c.engine.VelocityX.Read,c.engine.VelocityZ.Read);
            c.PreparePointVolumes();
            int elapsed=launch==906 ? 5 : launch==936 ? 30 : 6;
            Check(c.RateCursors().Single()==(1,launch,launch,elapsed) &&
                c.pendingTemperatureDeltas[cell]==(launch==906 ? .125f : 0f)+elapsed*.03125f &&
                c.pendingMoistureDeltas[cell]==(launch==906 ? .03125f : 0f)+elapsed*.015625f &&
                c.incomingTemperatureDeltas.All(v=>v==0) && c.incomingMoistureDeltas.All(v=>v==0) &&
                c.incomingOxygenDeltas.All(v=>v==0) && c.engine.Oxygen.Read.SequenceEqual(expected));
            for(int i=0;i<oxygen.Length;i++) Check(Bits(c.engine.PausedOxygenResidual(i))==Bits(residual[i]));
            Check(c.partialRestored && !c.RestorePartialWindow(interval,tick,true));
            if (launch==906)
            {
                Check(late.pendingTemperatureDeltas.Select(Bits).SequenceEqual(c.pendingTemperatureDeltas.Select(Bits)) &&
                    late.pendingMoistureDeltas.Select(Bits).SequenceEqual(c.pendingMoistureDeltas.Select(Bits)) &&
                    late.engine.Oxygen.Read.SequenceEqual(expected) &&
                    late.engine.Mist.Read.Select(Bits).SequenceEqual(c.engine.Mist.Read.Select(Bits)) &&
                    late.engine.heat.Select(Bits).SequenceEqual(c.engine.heat.Select(Bits)) &&
                    late.preparedPointCells.SequenceEqual(c.preparedPointCells) &&
                    late.preparedPointVolumes.Select(Bits).SequenceEqual(c.preparedPointVolumes.Select(Bits)));
                for(int i=0;i<oxygen.Length;i++) Check(Bits(late.engine.PausedOxygenResidual(i))==Bits(residual[i]));
                Find.TickManager.TicksGame=914;
                late.Deliver();
                Check(late.StageOldest(0) && late.pendingTemperatureDeltas[cell]==6*.03125f &&
                    late.pendingMoistureDeltas[cell]==6*.015625f && late.engine.Oxygen.Read.SequenceEqual(expected));
                late.Deliver();
                Check(late.committedTick==912 && !late.StageOldest(0));
            }
        }
        Console.WriteLine("PASS archived first and subsequent source drains, exact oxygen, no replay, rate ticks 5/30/6");
    }

    static void CheckOxygenResiduals()
    {
        const int tick=901, width=8, count=width*width;
        Find.TickManager.TicksGame=tick;
        Find.TickManager.Paused=true;
        Cases Start() => new Cases(0,width,width) { committedTick=900, incomingTemperatureDeltas=new float[count],
            incomingMoistureDeltas=new float[count] };
        var c=Start();
        var live=new float[count];
        var scratch=new float[count];
        live[9]=.375f;
        live[10]=-.25f;
        scratch[1]=.0625f;
        scratch[9]=.375f;
        c.engine.InstallPausedOxygen(live,scratch);
        c.incomingOxygenDeltas=new float[count];
        c.incomingOxygenDeltas[9]=.25f;
        c.incomingOxygenDeltas[10]=-2.5740482E-07f;
        var legacy=c.CapturePartialWindow(tick,true,true);
        var bytes=c.CapturePartialWindow(tick,true,true,true);
        Check(bytes!=null && BitConverter.ToInt32(bytes)==ResidualMagic);
        var target=Start();
        int records=8+legacy.Length+DigestBytes+4;
        void Reject(int offset,int value)
        {
            var body=bytes.Take(bytes.Length-DigestBytes).ToArray();
            BitConverter.GetBytes(value).CopyTo(body,offset);
            Check(!target.RestorePartialWindow(SealPayload(body),tick,true) && !target.partialRestored &&
                target.incomingOxygenDeltas==null && target.engine.PausedOxygenResidual(9)==0f);
        }
        Reject(4,int.MaxValue);
        Reject(8,ResidualMagic);
        Reject(8+legacy.Length-4,~BitConverter.ToInt32(legacy,legacy.Length-4));
        Reject(8+legacy.Length,0);
        Reject(records+4,Bits(float.NaN));
        Reject(records+4,Bits(.5001f));
        Reject(records+8,9);
        Reject(records+20,9);
        Reject(records+20,count);
        Reject(records+24,0);
        target.engine.Oxygen.Read[9]=22;
        Check(!target.RestorePartialWindow(bytes,tick,true));
        target.engine.Oxygen.Read[9]=21;
        target.engine.AddOxygenPercent(9,.25f);
        Check(!target.RestorePartialWindow(bytes,tick,true) && target.engine.PausedOxygenResidual(9)==.25f);
        target=Start();
        Check(!target.RestorePartialWindow(bytes,tick) && target.RestorePartialWindow(bytes,tick,true) &&
            !target.RestorePartialWindow(bytes,tick,true) && target.engine.PausedOxygenResidual(1,true)==.0625f &&
            target.engine.PausedOxygenResidual(9,true)==0f &&
            target.CapturePartialWindow(tick,true,true,true).SequenceEqual(bytes));
        var old=Start();
        Check(old.RestorePartialWindow(legacy,tick,true));
        foreach (var state in new[] { c,target,old })
            foreach (int i in new[] {9,10}) state.engine.AddOxygenPercent(i,state.incomingOxygenDeltas[i]);
        Check(old.engine.Oxygen.Read[9]==21 && target.engine.Oxygen.Read[9]==22 &&
            target.engine.Oxygen.Read.SequenceEqual(c.engine.Oxygen.Read) &&
            Enumerable.Range(0,count).All(i=>Bits(c.engine.PausedOxygenResidual(i))==Bits(target.engine.PausedOxygenResidual(i))));
        Console.WriteLine("PASS same oxygen drain, byte-only 21 vs uninterrupted and resumed 22, residuals exact");
    }

    static void CheckPartialRelease()
    {
        const int tick=901, size=64;
        Find.TickManager.TicksGame=tick;
        Find.TickManager.Paused=true;
        Cases Start() => new Cases(0,size,1) { committedTick=900, incomingTemperatureDeltas=new float[size],
            incomingMoistureDeltas=new float[size] };
        var c=Start();
        var target=Start();
        c.incomingMoistureDeltas[4]=64.75417f;
        c.incomingMistDeltas=new float[size];
        c.incomingMixWeight=new float[size];
        c.incomingMixHeat=new float[size];
        c.incomingMistDeltas[4]=.6457827f;
        c.incomingMixWeight[4]=.003750001f;
        c.incomingMixHeat[4]=.37500012f;
        c.pendingPointVolumes.Add(5,.002f);
        c.pendingPointVolumes.Add(4,.003750001f);
        var bytes=c.CapturePartialWindow(tick,true,true);
        Check(bytes!=null && BitConverter.ToInt32(bytes)==ReleasePartialMagic &&
            !c.AdditiveInputsReady(900,tick) && c.CapturePartialWindow(tick,true)==null &&
            !target.RestorePartialWindow(bytes,tick));
        target.pendingPointVolumes.Add(3,.01f);
        Check(!target.RestorePartialWindow(bytes,tick,true) && target.pendingPointVolumes[3]==.01f);
        target.pendingPointVolumes.Clear();
        int first=7*sizeof(int)+c.PartialMaskByteCount+4+OxygenCellBytes+4;
        void Reject(int offset,int value)
        {
            var body=bytes.Take(bytes.Length-DigestBytes).ToArray();
            BitConverter.GetBytes(value).CopyTo(body,first+offset);
            Check(!target.RestorePartialWindow(SealPayload(body),tick,true) && !target.partialRestored &&
                target.pendingPointVolumes.Count==0 && target.incomingMixHeat==null &&
                target.incomingMoistureDeltas[4]==0f);
        }
        Reject(4,Bits(float.NaN));
        Reject(8,0);
        Reject(8,Bits(-1f));
        Reject(8,Bits(float.Epsilon));
        Reject(12,Bits(float.PositiveInfinity));
        Reject(16,size+1);
        Reject(28,5);
        Reject(32,Bits(float.NaN));
        Check(target.RestorePartialWindow(bytes,tick,true) && !target.RestorePartialWindow(bytes,tick,true) &&
            target.pendingPointVolumes.SequenceEqual(c.pendingPointVolumes) &&
            target.CapturePartialWindow(tick,true,true).SequenceEqual(bytes));
        var wrapped=c.CapturePartialWindow(tick,true,true,true);
        var restored=Start();
        restored.incomingTemperatureDeltas[1]=.5f;
        Check(!restored.RestorePartialWindow(wrapped,tick,true) && restored.incomingTemperatureDeltas[1]==.5f &&
            restored.pendingPointVolumes.Count==0 && restored.incomingMixHeat==null);
        restored.incomingTemperatureDeltas[1]=0f;
        restored.pendingPointVolumes.Add(1,1f);
        Check(!restored.RestorePartialWindow(wrapped,tick,true) && restored.pendingPointVolumes[1]==1f);
        restored.pendingPointVolumes.Clear();
        Check(restored.RestorePartialWindow(wrapped,tick,true) &&
            restored.CapturePartialWindow(tick,true,true,true).SequenceEqual(wrapped));
        c.incomingMixHeat=null;
        Check(c.CapturePartialWindow(tick,true,true)==null);
        Console.WriteLine("PASS coupled moisture, mist, heat mix and ordered point volumes, staged refusals and no replay");
    }

    static void CheckPartialOxygen()
    {
        const int tick=7;
        var original=WindowStart();
        var target=WindowStart();
        Find.TickManager.TicksGame=tick;
        Find.TickManager.Paused=true;
        original.incomingTemperatureDeltas[0]=.125f;
        original.incomingMoistureDeltas[0]=.03125f;
        original.incomingOxygenDeltas=new[] { -0f, -2.5740482E-07f, 0f, 0f };
        Check(!original.AdditiveInputsReady(6,tick) && original.CapturePartialWindow(tick,true)==null &&
            original.CapturePartialWindow(tick,false,true)==null);
        var bytes=original.CapturePartialWindow(tick,true,true);
        Check(bytes!=null && BitConverter.ToInt32(bytes)==OxygenPartialMagic);
        Check(!target.RestorePartialWindow(bytes,tick));
        target.incomingOxygenDeltas=new[] { 1f,0f,0f,0f };
        Check(!target.RestorePartialWindow(bytes,tick,true) && target.incomingOxygenDeltas[0]==1f);
        target.incomingOxygenDeltas=null;
        int first=7*sizeof(int)+original.PartialMaskByteCount+sizeof(int);
        void Refuse(params (int offset,int bits)[] edits)
        {
            var body=bytes.Take(bytes.Length-DigestBytes).ToArray();
            foreach(var edit in edits) BitConverter.GetBytes(edit.bits).CopyTo(body,first+edit.offset);
            Check(!target.RestorePartialWindow(SealPayload(body),tick,true) && !target.partialRestored &&
                target.incomingOxygenDeltas==null && target.incomingTemperatureDeltas[0]==0);
        }
        Refuse((12,Bits(float.NaN)));
        // moving the record to blocked cell 2 is valid (Legacy parity).
        Refuse((16,3),(28,Bits(float.NaN)));
        Refuse((16,0));
        Refuse((28,0));
        Refuse((12,0),(20,Bits(1f)),(28,0));
        original.incomingOxygenDeltas[2]=.1f;
        Check(original.CapturePartialWindow(tick,true,true)==null);
        original.incomingOxygenDeltas[2]=0;
        original.incomingOxygenDeltas[3]=.2f;
        Check(original.CapturePartialWindow(tick,true,true)==null); // exceeds the dense budget
        original.incomingOxygenDeltas[3]=0;
        Check(target.RestorePartialWindow(bytes,tick,true) && !target.RestorePartialWindow(bytes,tick,true) &&
            target.incomingOxygenDeltas.Select(Bits).SequenceEqual(original.incomingOxygenDeltas.Select(Bits)) &&
            target.CapturePartialWindow(tick,true,true).SequenceEqual(bytes));
    }

    static void CheckPartialWindows(bool compact)
    {
        for (int offset = 1; offset < PartialInterval; offset++)
        {
            int tick = 6 + offset;
            var reference = WindowStart();
            reference.WindowInputs(7, tick);
            Check(reference.CapturePartialWindow(tick, compact) == null);
            Find.TickManager.Paused = true;
            byte[] payload = reference.CapturePartialWindow(tick, compact);
            Check(payload != null && BitConverter.ToInt32(payload, 0) == (compact ? CompactPartialMagic : PartialMagic) &&
                reference.CapturePartialWindow(tick, compact).SequenceEqual(payload));
            reference.WindowInputs(tick + 1, 12);
            Check(reference.Seal(12, interval: PartialInterval));
            reference.Deliver();

            var restored = WindowStart();
            if (tick >= 9) restored.continuousSources[1].RatesPerTick = WindowRates(-.27f, .031f);
            Find.TickManager.TicksGame = tick;
            Find.TickManager.Paused = true;
            byte[] fresh = restored.CapturePartialWindow(tick, compact);
            if (offset == 3) CheckPartialRefusals(restored, payload, tick, compact);
            Check(restored.CapturePartialWindow(tick, compact).SequenceEqual(fresh));
            Check(restored.RestorePartialWindow(payload, tick) && restored.CapturePartialWindow(tick, compact).SequenceEqual(payload));
            Check(restored.continuousSources[1].LastAppliedTick == (tick >= 9 ? 9 : 6));
            Check(!restored.RestorePartialWindow(payload, tick) && restored.CapturePartialWindow(tick, compact).SequenceEqual(payload));
            restored.WindowInputs(tick + 1, 12);
            Check(restored.Seal(12, interval: PartialInterval));
            restored.Deliver();
            SameCommittedFields(reference, restored);

            // No more one-shots. The next full window applies continuous rates once.
            Check(reference.Seal(18, interval: PartialInterval) && restored.Seal(18, interval: PartialInterval));
            reference.Deliver();
            restored.Deliver();
            SameCommittedFields(reference, restored);
        }

        var empty = WindowStart();
        Find.TickManager.TicksGame = 7;
        Find.TickManager.Paused = true;
        var zero = empty.CapturePartialWindow(7, compact);
        Check(zero != null && empty.RestorePartialWindow(zero, 7) && !empty.RestorePartialWindow(zero, 7));
        Console.WriteLine($"PASS five paused partial windows ({(compact ? "compact" : "dense")}), exact accepted temperature/moisture, rate-change cursors and no replay");
    }

    // Manufactured stopped branch. Exercise distinct fractional delivery
    // balances with a source registered after the last represented launch.
    static void CheckStoppedBranchWindow()
    {
        const int anchor=900, tick=901, due=906, cell=2323;
        const string species="AO_BlindSmoke";
        var graph=StoppedBranch(false);
        int id=graph.Grilles[0].Id;
        Cases Start(int owner)
        {
            Find.TickManager.TicksGame=tick;
            Find.TickManager.Paused=true;
            var state=new Cases(0,250,250) { committedTick=anchor };
            state.incomingTemperatureDeltas=new float[state.engine.Size];
            state.incomingMoistureDeltas=new float[state.engine.Size];
            var grille=new Thing { Map=state.map, thingIDNumber=owner, Position=(cell%250,cell/250) };
            Check(state.RegisterContinuousSource(grille,"b10-partial",cell,WindowRates(.03125f,.015625f))==1);
            return state;
        }

        var reference=Start(id);
        Check(reference.TryPair(cell,.125f,.03125f));
        var input=reference.CapturePartialWindow(tick,compact:true);
        Check(input!=null && BitConverter.ToInt32(input,0)==CompactPartialMagic);
        var debt=new[] {.125,.25,.375,.5};
        graph.GasAmountRef=(double[])graph.NodeAmount.Clone();
        graph.GasConc.Add(species,new double[graph.NodeCount]);
        graph.GasTakeCarry.Add(species,new double[4]);
        graph.GasGiveCarry.Add(species,(double[])debt.Clone());
        var ledger=new DuctDeliveries(0,250,250);
        Check(ledger.Collect(0,graph,true) && graph.GasGiveCarry.Count==0);
        string payload=ledger.Capture(), history=graph.CaptureBoundedHistory(0,tick,true);
        for (int i=0;i<debt.Length;i++) Check(ledger.Due(graph.Grilles[i].Port,species)==debt[i]);
        Find.TickManager.TicksGame=due;
        Check(reference.CapturePartialWindow(due,compact:true)==null);
        Find.TickManager.Paused=false;
        Check(reference.Seal(due,interval:PartialInterval));
        reference.Deliver();

        Find.TickManager.TicksGame=tick;
        Find.TickManager.Paused=true;
        var receiver=StoppedBranch(true);
        Check(receiver.Grilles[0].Port!=cell);
        var next=receiver.RestoreBoundedHistory(0,tick,true,history);
        var loaded=DuctDeliveries.Restore(0,250,250,payload);
        Check(next.Grilles[0].Port==cell && next.Grilles[0].Id==id &&
            next.Grilles.Select(g=>g.Port).SequenceEqual(graph.Grilles.Select(g=>g.Port)));
        var wrong=Start(id+1);
        Check(!wrong.RestorePartialWindow(input,tick) && !wrong.partialRestored);
        Check(!loaded.ReturnToSurvivors(0,next,true,history,due) &&
            loaded.Capture()==payload && next.GasGiveCarry.Count==0);
        var resume=Start(next.Grilles[0].Id);
        Check(resume.RestorePartialWindow(input,tick) && !resume.RestorePartialWindow(input,tick));
        Check(loaded.ReturnToSurvivors(0,next,true,history,tick) &&
            !loaded.ReturnToSurvivors(0,next,true,history,tick));
        Check(loaded.Capture()=="1:0:250:250:0" && next.GasGiveCarry[species].SequenceEqual(debt));
        Find.TickManager.Paused=false;
        Check(resume.Seal(due,interval:PartialInterval));
        resume.Deliver();
        SameCommittedFields(reference,resume);
        Check(resume.engine.heat[cell]==.28125f && resume.engine.water[cell]==.109375f &&
            !resume.Seal(due,interval:PartialInterval) && next.GasGiveCarry[species].SequenceEqual(debt));
        // During continued play the graph keeps the four credits. Collecting into
        // the terminal ledger after the first receipt would remove them from it.
        var zero=new float[250*250];
        var temperature=Enumerable.Repeat(21f,zero.Length).ToArray();
        var mask=Enumerable.Repeat(1f,zero.Length).ToArray();
        Array.Fill(next.GrilleOpening,1f);
        var live=next.GasGiveCarry[species];
        Check(loaded.PreviewCollection(1,next,true)==null && loaded.PreviewCollection(0,next,false)==null);
        live[2]=double.NaN;
        Check(loaded.PreviewCollection(0,next,true)==null && double.IsNaN(live[2]));
        live[2]=debt[2];
        for(int pass=0;pass<2;pass++)
        {
            var cycle=new BoundedDuctCycle(next);
            next.PrepareStep(zero,101325,temperature,zero,zero,mask,.2,12,.2);
            var flows=new double[4];
            next.EvaluateFlows(zero,flows,null);
            Check(flows.All(v=>v==0) && !loaded.Collect(0,next,true));
            next.Record(flows,new double[4]);
            next.FinishStep(101325);
            var step=SnapshotGasStep(next);
            step.Substeps=next.Substeps(step.ChainQ,step.GrilleQ,step.Amount,step.Dt);
            cycle.Enqueue(next,step);
            Check(loaded.PreviewCollection(0,next,true)==null && !loaded.Collect(0,next,true) && next.PendingGas.Count==1);
            cycle.RequireQueued(next,next,true);
            DrainQueue(next,step); // Amount receipt only. No species movement at zero flow.
            cycle.Complete(next,next);
            Check(loaded.PreviewCollection(0,next,true)==payload && ReferenceEquals(live,next.GasGiveCarry[species]));
            Check(next.GasGiveCarry[species].SequenceEqual(debt) && loaded.Capture()=="1:0:250:250:0" &&
                !loaded.ReturnToSurvivors(0,next,true,history,tick));
        }
        Check(loaded.Collect(0,next,true) && loaded.Capture()==payload && next.GasGiveCarry.Count==0);
        Console.WriteLine("PASS two stopped branch receipts, four graph-owned balances and terminal collection");
    }

    static void CheckCompactPartialMap()
    {
        const int tick = 403, width = 250, cell = 2346;
        Cases Start()
        {
            var map = new Cases(mapId: 0, width: width, height: width) { committedTick = tick - 1 };
            map.incomingTemperatureDeltas = new float[map.engine.Size];
            map.incomingMoistureDeltas = new float[map.engine.Size];
            // Exercise both mask bits on a full-size map and leave the source cell open.
            for (int i = 0; i < map.engine.Size; i += 7) map.engine.ObstacleMask[i] = 0f;
            Find.TickManager.TicksGame = tick;
            Find.TickManager.Paused = true;
            var owner = new Thing { Map = map.map, thingIDNumber = 42658, Position = (cell % width, cell / width) };
            Check(map.RegisterContinuousSource(owner, "b10-partial", cell, WindowRates(.03125f, .015625f)) == 1);
            return map;
        }

        var reference = Start();
        Check(reference.TryPair(cell, .125f, .03125f));
        byte[] dense = reference.CapturePartialWindow(tick);
        byte[] compact = reference.CapturePartialWindow(tick, compact: true);
        Check(dense.Length == 750113 && compact.Length == 7942);
        var fromDense = Start();
        var fromCompact = Start();
        // Reject a mismatched bit anywhere in the map even if its cell has no queued deltas.
        int lastCell = fromCompact.engine.Size - 1;
        float lastMask = fromCompact.engine.ObstacleMask[lastCell];
        fromCompact.engine.ObstacleMask[lastCell] = 1f - lastMask;
        Check(!fromCompact.RestorePartialWindow(compact, tick) && !fromCompact.partialRestored);
        fromCompact.engine.ObstacleMask[lastCell] = lastMask;
        Check(fromDense.RestorePartialWindow(dense, tick) && fromCompact.RestorePartialWindow(compact, tick));
        Check(fromDense.CapturePartialWindow(tick, compact: true).SequenceEqual(compact) &&
            fromCompact.CapturePartialWindow(tick).SequenceEqual(dense));

        // Signed zero is a distinct payload bit, even on an obstacle cell.
        reference.incomingTemperatureDeltas[0] = BitConverter.Int32BitsToSingle(int.MinValue);
        var signed = Start();
        Check(signed.RestorePartialWindow(reference.CapturePartialWindow(tick, compact: true), tick) &&
            Bits(signed.incomingTemperatureDeltas[0]) == int.MinValue);

        // Masks outside the bitset's exact domain and dense queues keep the original format.
        reference.engine.ObstacleMask[lastCell] = .5f;
        Check(reference.CapturePartialWindow(tick, compact: true).SequenceEqual(reference.CapturePartialWindow(tick)));
        Array.Fill(reference.engine.ObstacleMask, 1f);
        Array.Fill(reference.incomingTemperatureDeltas, .125f);
        Check(reference.CapturePartialWindow(tick, compact: true).SequenceEqual(reference.CapturePartialWindow(tick)));
        Console.WriteLine($"PASS 250x250 full-mask identity, signed-zero input and dense fallbacks; {dense.Length} bytes -> {compact.Length} bytes");
    }

    static void CheckPartialRefusals(Cases target, byte[] valid, int tick, bool compact)
    {
        void Refuse(byte[] payload, int at)
        {
            byte[] before = target.CapturePartialWindow(tick);
            Check(before != null && !target.RestorePartialWindow(payload, at) &&
                before.SequenceEqual(target.CapturePartialWindow(tick)));
        }

        byte[] corrupt = (byte[])valid.Clone();
        corrupt[7 * sizeof(int) + 4] ^= 1;
        Refuse(corrupt, tick);
        Refuse(null, tick);
        Refuse(valid.Take(valid.Length - 1).ToArray(), tick);
        Refuse(valid, tick + 1);

        byte[] body = valid.Take(valid.Length - DigestBytes).ToArray();
        Refuse(SealPayload(body.Take(body.Length - 1).ToArray()), tick);
        Refuse(SealPayload(body.Concat(new byte[] { 0 }).ToArray()), tick);
        byte[] Changed(int position, int value, bool oneByte = false)
        {
            byte[] copy = (byte[])body.Clone();
            using (var stream = new MemoryStream(copy))
            using (var writer = new BinaryWriter(stream))
            {
                stream.Position = position;
                if (oneByte) writer.Write((byte)value);
                else writer.Write(value);
            }
            return SealPayload(copy);
        }

        const int cellStart = 7 * sizeof(int);
        int countStart = cellStart + target.PartialMaskByteCount;
        int firstCell = compact ? countStart + sizeof(int) : cellStart;
        int firstSource = firstCell + PartialCellBytes * (compact ? BitConverter.ToInt32(body, countStart) : target.engine.Size);
        int secondSource;
        using (var stream = new MemoryStream(body))
        using (var reader = new BinaryReader(stream, PartialEncoding))
        {
            stream.Position = firstSource + 10 * sizeof(int);
            Check(ReadSourceKey(reader, "moving-rate"));
            secondSource = (int)stream.Position;
        }
        if (compact)
        {
            Refuse(Changed(cellStart, body[cellStart] ^ (1 << 2), oneByte: true), tick);
            Refuse(Changed(cellStart, body[cellStart] | (1 << 7), oneByte: true), tick);
            Refuse(Changed(countStart, -1), tick);
            Refuse(Changed(countStart, target.engine.Size + 1), tick);
            Refuse(Changed(firstCell, target.engine.Size), tick);
            Refuse(Changed(firstCell + PartialCellBytes, BitConverter.ToInt32(body, firstCell)), tick);
            // a finite value on a blocked cell is valid (Legacy parity);
            // the blocked-cell record no longer refuses the window.
            byte[] withEmptyRecord = (byte[])body.Clone();
            Array.Clear(withEmptyRecord, firstCell + sizeof(int), 2 * sizeof(int));
            Refuse(SealPayload(withEmptyRecord), tick);
        }
        else Refuse(Changed(cellStart, Bits(.5f)), tick);
        Refuse(Changed(firstSource + 10 * sizeof(int), 129), tick);
        Refuse(Changed(firstSource + 10 * sizeof(int), 0x00FF000B), tick);
        Refuse(Changed(sizeof(int), 8), tick);
        Refuse(Changed(5 * sizeof(int), 5), tick);
        Refuse(Changed(firstCell + sizeof(int), Bits(float.NaN)), tick);
        Refuse(Changed(firstSource + sizeof(int), 103), tick);
        Refuse(Changed(firstSource + 2 * sizeof(int), 0), tick);
        Refuse(Changed(firstSource + 3 * sizeof(int), 0), tick);
        Refuse(Changed(firstSource + 5 * sizeof(int), Bits(.27f)), tick);
        Refuse(Changed(firstSource + 7 * sizeof(int), tick + 1), tick);
        Refuse(Changed(secondSource, 1), tick);
        var blocked = new float[target.engine.Size];
        target.incomingMistDeltas = target.incomingGroundTemperatureDeltas = target.incomingVelocityXDeltas =
            target.incomingVelocityZDeltas = target.incomingPressureDeltas = target.incomingOxygenDeltas =
            target.incomingExplosionVelocityX = target.incomingExplosionVelocityZ =
            target.incomingExplosionPressureResidue = target.incomingMixWeight = target.incomingMixHeat = blocked;
        blocked[1] = 1;
        string reason=target.PartialRefusal(tick);
        Check(reason.Contains("windZ count=1 first=1") && reason.Contains("mixHeat count=1 first=1"));
        Check(target.CapturePartialWindow(tick) == null && !target.RestorePartialWindow(valid, tick) && blocked[1] == 1);
        blocked[1] = 0;
        // held explosion inputs stay in place for the Legacy
        // handoff; they no longer refuse the window, other channels still do.
        var blast = new float[target.engine.Size];
        blast[1] = 1;
        target.incomingExplosionVelocityX = target.incomingExplosionVelocityZ = target.incomingExplosionPressureResidue = blast;
        reason = target.PartialRefusal(tick);
        Check(reason != null && reason.Contains("explosionPressure count=1 first=1"));
        target.heldExplosion = true;
        reason = target.PartialRefusal(tick);
        Check(reason == null || !reason.Contains("explosion"));
        target.heldExplosion = false;
        target.incomingExplosionVelocityX = target.incomingExplosionVelocityZ = target.incomingExplosionPressureResidue = blocked;
        Check(target.TryPair(0, .125f, .25f));
        Refuse(valid, tick);
        target.incomingTemperatureDeltas[0] = target.incomingMoistureDeltas[0] = 0f;
    }
}
