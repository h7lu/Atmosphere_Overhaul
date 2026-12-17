using System;
using System.Collections.Generic;

// Detached source accounting, including ordered oxygen replacements.
partial class Cases
{
    readonly object incomingDeltasLock = new object(), continuousSourcesLock = new object();
    readonly Dictionary<int, ContinuousSource> continuousSources = new Dictionary<int, ContinuousSource>();
    readonly Engine engine;
    readonly object map = new object();
    readonly NoPatch temporalPatchManager = new NoPatch();
    float[] incomingTemperatureDeltas, incomingMoistureDeltas;
    readonly float[] pendingTemperatureDeltas, pendingMoistureDeltas;
    int CurrentGameTick => Find.TickManager.TicksGame;

    void DrainMoisture() => DrainExternalIncomingDeltasUnsafe();

    void Collect(int tick)
    {
        Find.TickManager.TicksGame = tick;
        Array.Clear(pendingTemperatureDeltas, 0, 2);
        Array.Clear(pendingMoistureDeltas, 0, 2);
        DrainIncomingTemperatureDeltasUnsafe();
        DrainMoisture();
        ApplyContinuousSourcesUnsafe();
    }

    void Consume(float t0, float m0, float t1, float m1)
    {
        for (int i = 0; i < 8; i++) // Eight equal 12-tick shares of a 96-tick batch.
        {
            engine.ApplyTemperatureDeltas(pendingTemperatureDeltas, 0.125f);
            engine.ApplyMoistureDeltas(pendingMoistureDeltas, 0.125f);
        }
        Check(engine.heat[0] == t0 && engine.water[0] == m0 &&
              engine.heat[1] == t1 && engine.water[1] == m1);
    }

    static void Check(bool ok)
    {
        if (!ok) throw new Exception("Source accounting mismatch");
    }

    void Run()
    {
        var owner = new Thing { Map = map };
        continuousSources.Add(1, new ContinuousSource { Id = 1, Owner = owner, SourceKey = "test",
            RatesPerTick = new AtmosphereSourceRates { TemperaturePerTick = 0.25f, MoisturePerTick = 0.5f } });
        Find.TickManager.TicksGame = 32;
        Check(UpdateContinuousSource(owner, 1, 1,
            new AtmosphereSourceRates { TemperaturePerTick = 0.5f, MoisturePerTick = 0.125f }));
        EnqueueTemperatureExternalDelta(0, -1);
        EnqueueMoistureExternalDelta(0, 3);
        Collect(96);
        Check(continuousSources[1].LastApplicationDeltaTicks == 64);
        Find.TickManager.TicksGame = 97;
        EnqueueTemperatureExternalDelta(0, 4);
        EnqueueMoistureExternalDelta(1, 5);
        Consume(7, 19, 32, 8);

        Find.TickManager.TicksGame = 120;
        Check(UnregisterContinuousSource(owner, 1));
        Check(!UnregisterContinuousSource(owner, 1));
        Collect(192);
        Consume(11, 19, 44, 16);
        Collect(288);
        Consume(11, 19, 44, 16);

        // A changed mask can silently suppress accepted inputs even when queue totals are correct.
        EnqueueTemperatureExternalDelta(0, 2);
        EnqueueMoistureExternalDelta(0, 3);
        engine.ObstacleMask[0] = 0;
        Collect(384);
        Check(pendingTemperatureDeltas[0] == 2 && pendingMoistureDeltas[0] == 3);
        Consume(11, 19, 44, 16);
        engine.ApplyDivergenceDeltas(new float[] { 2, 4 }, 0.5f);
        Check(engine.externalDivergence[0] == 0 && engine.externalDivergence[1] == 2);
        engine.ObstacleMask[0] = 1;
        Collect(480);
        Consume(11, 19, 44, 16);
        engine.ApplyDivergenceDeltas(null, 1);
        Check(engine.externalDivergence[1] == 0);
        Console.WriteLine("PASS 96/12 heat + moisture, move/rate, impulses, unregister, next batch, no replay; " +
            "witness blocked cell drops 2 heat, 3 moisture and suppresses divergence; divergence resets");
    }

    void CheckCut()
    {
        var owner=new Thing { Map=map };
        continuousSources.Add(1,new ContinuousSource { Id=1, Owner=owner, SourceKey="test",
            RatesPerTick=new AtmosphereSourceRates { TemperaturePerTick=.25f, MoisturePerTick=.5f } });
        Find.TickManager.TicksGame=4;
        Check(UpdateContinuousSource(owner,1,1,
            new AtmosphereSourceRates { TemperaturePerTick=.5f, MoisturePerTick=.125f }));
        Collect(12);
        Find.TickManager.TicksGame=13;
        EnqueueTemperatureExternalDelta(0,2);
        EnqueueMoistureExternalDelta(0,3);
        engine.ApplyTemperatureDeltas(pendingTemperatureDeltas,1);
        engine.ApplyMoistureDeltas(pendingMoistureDeltas,1);
        Check(engine.heat[0]==1 && engine.water[0]==2 && engine.heat[1]==4 && engine.water[1]==1);
        Collect(24);
        Check(pendingTemperatureDeltas[0]==2 && pendingMoistureDeltas[0]==3 &&
            pendingTemperatureDeltas[1]==6 && pendingMoistureDeltas[1]==1.5f);

        // Force a producer between the two independent drains.
        Array.Clear(pendingTemperatureDeltas);
        Array.Clear(pendingMoistureDeltas);
        DrainIncomingTemperatureDeltasUnsafe();
        EnqueueTemperatureExternalDelta(0,2);
        EnqueueMoistureExternalDelta(0,3);
        DrainMoisture();
        Check(pendingTemperatureDeltas[0]==0 && pendingMoistureDeltas[0]==3);
        Collect(36);
        Check(pendingTemperatureDeltas[0]==2 && pendingMoistureDeltas[0]==0);
        Console.WriteLine("PASS 12-tick cut and split-drain counterexample");
    }

    static void Main()
    {
        new Cases().CheckCut();
        new Cases().Run();
        new Cases().CheckSealedCut();
        CheckPartialWindows();
        CheckBoundedIncomingTargets();
        CheckBoundedWind();
        CheckOrderedInputs();
        CheckRecovery();
        CheckOffers();
        CheckSourceChannels();
        CheckOxygenMix();
        CheckBlockedOxygenOperations();
        CheckOxygenSave();
        CheckPendingEnvironment();
        CheckProjectionDebt();
        CheckPlantClock();
    }

    static class Find { public static readonly Clock TickManager = new Clock(); }
    class Clock { public int TicksGame; public bool Paused; }
    class NoPatch
    {
        public bool OwnsCore(int i) => false;
        public void RecordImpulse(int tick, int i, float temperature = 0, float moisture = 0,
            float velocityX = 0, float velocityZ = 0, float oxygen = 0, float mist = 0,
            float pressure = 0, float groundTemperature = 0) { }
        public void RequestExpansion(int i) => throw new NotSupportedException();
        public void ApplyOwnedSource(int i, params float[] values) => throw new NotSupportedException();
        public void TryBlendSample(int i, ref LocalAtmosphereSample sample) { }
    }

    readonly Settings settings = new Settings();
    class Settings { public float MaxWindSpeed => 10f; }
    static class Mathf
    {
        public static float Pow(float x, float y) => MathF.Pow(x, y);
        public static float Clamp01(float x) => Math.Clamp(x, 0f, 1f);
        public static float Clamp(float x, float lo, float hi) => Math.Clamp(x, lo, hi);
        public static float Min(float x, float y) => MathF.Min(x,y);
        public static float Max(float x, float y) => MathF.Max(x, y);
    }
    void EnqueueMistExternalDelta(int i, float v) => Check(v == 0);
    void EnqueueGroundTemperatureExternalDelta(int i, float v) => Check(v == 0);
    void EnqueuePressureExternalDelta(int i, float v) => Check(v == 0);
}

public class Thing
{
    public int thingIDNumber;
    public object Map;
    public bool Destroyed, Spawned = true;
    public (int x, int z) Position;
}

public struct Vector2
{
    public float x, y;
    public Vector2(float x, float y) { this.x = x; this.y = y; }
    public static Vector2 ClampMagnitude(Vector2 v, float max)
    {
        float length = MathF.Sqrt(v.x * v.x + v.y * v.y);
        return length > max ? new Vector2 { x = v.x * (max / length), y = v.y * (max / length) } : v;
    }
}
public struct LocalAtmosphereSample { public float VelocityX, VelocityZ; }

partial class Engine
{
    public Engine(int width, int height)
    {
        Width = width;
        Height = height;
        ObstacleMask = new float[Size];
        Array.Fill(ObstacleMask, 1f);
        externalDivergence = new float[Size];
        FaceOpenX = new float[Size]; FaceOpenZ = new float[Size];
        heat = new float[Size];
        water = new float[Size];
        VelocityX = new Field(Size);
        VelocityZ = new Field(Size);
        Oxygen = new ByteField { Read = new byte[Size], Snapshot = new byte[Size] };
        Array.Fill(Oxygen.Read,(byte)21);
        Array.Fill(Oxygen.Snapshot,(byte)21);
    }

    public int Size => Width * Height;
    public int Width { get; }
    public int Height { get; }
    public float[] ObstacleMask, externalDivergence;
    public float[] FaceOpenX, FaceOpenZ;
    public float[] heat, water;
    // Intercept before field clamping, thermodynamics or transport.
    public float GetTemperature(int i) => heat[i];
    public void AddTemperatureDelta(int i, float v) => heat[i] += v;
    void AddMoistureDelta(int i, float v) => water[i] += v;
    bool compressibleActive => false;
    float[] RoofMask => throw new NotSupportedException();
    void NoteThermalExpansion(int i, float v) => throw new NotSupportedException();
    void NoteVaporVolume(int i, float v) => throw new NotSupportedException();
    public class Field
    {
        public float[] Read { get; }
        public Field(int size) { Read = new float[size]; }
    }
    public Field Mist { get; set; }
    public Field VelocityX { get; }
    public Field VelocityZ { get; }
    public Field Pressure => null;
    public float[] GroundTemperature => null;
    public class ByteField { public byte[] Read, Snapshot; }
    public ByteField Oxygen { get; }
    private float[] oxygenResidual, oxygenResidualWrite;
    static class Mathf
    {
        public static int RoundToInt(float v) => (int)Math.Round(v,MidpointRounding.ToEven);
        public static float Clamp(float v,float lo,float hi) => Math.Clamp(v,lo,hi);
    }
    public LocalAtmosphereSample SampleSnapshot(int i) =>
        new LocalAtmosphereSample { VelocityX = VelocityX.Read[i], VelocityZ = VelocityZ.Read[i] };
    public Action OnConnectivityRead;
    public int AirMoverComponentOf(int i) { OnConnectivityRead?.Invoke(); return 0; }
    public bool IsSealedComponent(int i) => false;
    public int ComponentCellCount(int i) => 1;
}
