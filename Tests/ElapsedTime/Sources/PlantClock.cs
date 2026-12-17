using System;
using System.Collections.Generic;

partial class Cases
{
    internal float LatentHeatPerVaporUnit => 2.5f;

    // Source-link ApplyFluxes and the real batch enqueue. Count elapsed
    // breathing offers without simulating a pawn or changing a fuel tank.
    partial class PlantClock
    {
        public int lastFluxTick=-1, lastBreathTick=-1;
        public readonly Cases atmosphere=new Cases();
        public readonly List<int> breathing=new List<int>();
        readonly object map=new object();
        const int Cells=2;
        readonly List<int> touched=new List<int>();
        readonly float[] respO2PercentPerTick=new float[Cells], dayO2PercentPerTick=new float[Cells],
            dayWaterKgPerTick=new float[Cells], vaporHpaPerKg=new float[Cells], capacity=new float[Cells],
            soil=new float[Cells], batchO2=new float[Cells], batchVapor=new float[Cells], batchTemp=new float[Cells];
        bool dayTime;
        bool IsDay(object _) => dayTime;
        void AddBreathing(int dt) => breathing.Add(dt);
        CompRefuelable TankAt(int _) => throw new NotSupportedException();
        class CompRefuelable
        {
            public float Fuel => throw new NotSupportedException();
            public void ConsumeFuel(float _) => throw new NotSupportedException();
        }
        static class WorkGiver_WaterPlants { public const float MmPerUnit=1; }

        public void Rates()
        {
            respO2PercentPerTick[0]=-.00390625f;
            dayO2PercentPerTick[0]=.0078125f;
            dayWaterKgPerTick[0]=.015625f;
            vaporHpaPerKg[0]=.5f;
        }

        public void Tick(int tick,bool day=false)
        {
            if (tick%FluxIntervalTicks!=0) return;
            dayTime=day;
            ApplyFluxes(tick);
        }

        public float Oxygen => atmosphere.incomingOxygenDeltas?[0] ?? 0f;
        public float Moisture => atmosphere.incomingMoistureDeltas?[0] ?? 0f;
        public float Heat => atmosphere.incomingTemperatureDeltas?[0] ?? 0f;
    }

    static void CheckPlantClock()
    {
        // Map 0, active from tick 30. Introduce the plant at the cut to
        // distinguish already accepted impulses from the next rate batch.
        var uninterrupted=new PlantClock();
        for (int tick=30;tick<=900;tick+=30) uninterrupted.Tick(tick);
        Check(uninterrupted.lastFluxTick==900 && uninterrupted.lastBreathTick==870);
        uninterrupted.breathing.Clear();
        uninterrupted.Rates();
        var reset=new PlantClock();
        var ratesOnly=new PlantClock();
        ratesOnly.Rates();
        var clocksOnly=new PlantClock { lastFluxTick=900,lastBreathTick=870 };
        var both=new PlantClock { lastFluxTick=900,lastBreathTick=870 };
        both.Rates();
        var arms=new[] { uninterrupted,reset,ratesOnly,clocksOnly,both };
        foreach (var arm in arms)
        {
            arm.Tick(906);
            Check(arm.Oxygen==0 && arm.breathing.Count==0);
            arm.Tick(930);
            arm.Tick(930);
        }
        Check(uninterrupted.Oxygen==-.1171875f && both.Oxygen==uninterrupted.Oxygen &&
            ratesOnly.Oxygen==0 && clocksOnly.Oxygen==0 && reset.Oxygen==0);
        foreach (var arm in arms) arm.Tick(960,true);
        foreach (var arm in new[] { uninterrupted,both })
            Check(arm.Oxygen==0 && arm.Moisture==.234375f && arm.Heat==-.5859375f &&
                arm.breathing.Count==1 && arm.breathing[0]==60 && arm.lastBreathTick==930);
        Check(ratesOnly.Oxygen==.1171875f && ratesOnly.breathing.Count==0 &&
            clocksOnly.Oxygen==0 && clocksOnly.Moisture==0 && clocksOnly.breathing.Count==1 &&
            reset.Moisture==0 && reset.breathing.Count==0);
        Console.WriteLine("PASS 930/960 producer witness: clocks and rates together match, either alone misses an offer");
    }
}
