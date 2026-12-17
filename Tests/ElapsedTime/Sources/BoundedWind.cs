using System;

partial class Cases
{
    BoundedWindInputs boundedWindInputs;

    static AtmosphereSourceRates TargetWind(float x, float z, float blend) => new AtmosphereSourceRates
    {
        MaintainTargetWind = true,
        TargetWind = new Vector2 { x = x, y = z },
        TargetWindBlendPerTick = blend
    };

    BoundedWindInputs LaunchWind(int tick)
    {
        Find.TickManager.TicksGame = tick;
        Check(boundedWindInputs == null && DrainBoundedIncoming(6) == tick);
        return TakeWindInputs();
    }

    BoundedWindInputs TakeWindInputs()
    {
        var inputs = boundedWindInputs;
        Check(inputs != null);
        boundedWindInputs = null;
        return inputs;
    }

    static void RejectWind(Action apply)
    {
        try { apply(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Bounded wind accepted an invalid application");
    }

    void CheckWindHandoff()
    {
        Find.TickManager.TicksGame = 0;
        var owner = new Thing { Map = map };
        int id = RegisterContinuousSource(owner, "command", 0, TargetWind(4, -2, .5f));
        Check(id > 0);
        Find.TickManager.TicksGame = 2;
        Check(DrainBoundedIncoming(6) == 2);
        RefuseIncoming("unclaimed wind handoff");
        var old = TakeWindInputs();
        Check(continuousSources[id].LastAppliedTick == 2);

        // The command and destination change after the cut. The elapsed interval belongs to the old snapshot.
        Check(UpdateContinuousSource(owner, id, 1, TargetWind(0, 12, 1)));
        Check(incomingVelocityXDeltas == null && incomingVelocityZDeltas == null);
        var sameTick = LaunchWind(2);
        var vx = new[] { 0f, 3f };
        var vz = new[] { 2f, 5f };
        sameTick.Apply(vx, vz);
        Check(vx[0] == 0 && vz[0] == 2 && vx[1] == 3 && vz[1] == 5);
        RejectWind(() => old.Apply(vx, vx));
        RejectWind(() => old.Apply(vx, new float[1]));
        Check(vx[0] == 0 && vz[0] == 2 && vx[1] == 3 && vz[1] == 5);
        old.Apply(vx, vz);
        Check(vx[0] == 3 && vz[0] == -1 && vx[1] == 3 && vz[1] == 5);
        RejectWind(() => old.Apply(vx, vz));
        Check(vx[0] == 3 && vz[0] == -1 && vx[1] == 3 && vz[1] == 5);

        var current = LaunchWind(3);
        Check(continuousSources[id].LastAppliedTick == 3);
        Check(UnregisterContinuousSource(owner, id));
        Check(incomingVelocityXDeltas == null && incomingVelocityZDeltas == null);
        current.Apply(vx, vz);
        Check(vx[0] == 3 && vz[0] == -1 && vx[1] == 0 && vz[1] == 10);

        var empty = LaunchWind(4);
        empty.Apply(vx, vz);
        RejectWind(() => empty.Apply(vx, vz));
        Check(vx[0] == 3 && vz[0] == -1 && vx[1] == 0 && vz[1] == 10);
    }

    void CheckQueuedWind()
    {
        Find.TickManager.TicksGame = 0;
        var owner = new Thing { Map = map };
        int id = RegisterContinuousSource(owner, "flushed command", 0, TargetWind(4, -2, .5f));
        Check(id > 0);
        var vx = engine.VelocityX.Read;
        var vz = engine.VelocityZ.Read;
        vz[0] = 2;
        Find.TickManager.TicksGame = 2;
        Check(UpdateContinuousSource(owner, id, null, TargetWind(8, 4, .5f)));
        Check(continuousSources[id].LastAppliedTick == 2 && continuousSources[id].LastApplicationDeltaTicks == 2);
        Check(incomingVelocityXDeltas[0] == 3 && incomingVelocityZDeltas[0] == -3);

        var sameTick = LaunchWind(2);
        Check(vx[0] == 3 && vz[0] == -1 && incomingVelocityXDeltas[0] == 0 && incomingVelocityZDeltas[0] == 0);
        sameTick.Apply(vx, vz);
        Check(vx[0] == 3 && vz[0] == -1);

        var current = LaunchWind(3);
        current.Apply(vx, vz);
        Check(vx[0] == 5.5f && vz[0] == 1.5f);
    }

    void CheckWindOrder()
    {
        Find.TickManager.TicksGame = 0;
        var owner = new Thing { Map = map };
        Check(RegisterContinuousSource(owner, "first", 0, TargetWind(4, -4, .5f)) > 0);
        Check(RegisterContinuousSource(owner, "no blend", 0, TargetWind(9, 0, 0)) > 0);
        Check(RegisterContinuousSource(owner, "second", 0, TargetWind(-4, 8, .5f)) > 0);
        Check(RegisterContinuousSource(owner, "zero target", 1, TargetWind(0, 0, 1)) > 0);
        var inputs = LaunchWind(1);
        var vx = new[] { 0f, -3f };
        var vz = new[] { 0f, 5f };
        inputs.Apply(vx, vz);
        Check(vx[0] == -1 && vz[0] == 3 && vx[1] == 0 && vz[1] == 0);
        RejectWind(() => inputs.Apply(vx, vz));
        Check(vx[0] == -1 && vz[0] == 3 && vx[1] == 0 && vz[1] == 0);
    }

    void CheckExpiredWind()
    {
        Find.TickManager.TicksGame = 10;
        var retired = new Thing { Map = map };
        int oldId = RegisterContinuousSource(retired, "expired", 0, TargetWind(-9, 0, 1));
        Check(oldId > 0);
        retired.Destroyed = true;
        var expired = LaunchWind(10);
        var vx = new[] { 3f, 5f };
        var vz = new[] { 7f, 9f };
        expired.Apply(vx, vz);
        Check(!continuousSources.ContainsKey(oldId) && vx[0] == 3 && vz[0] == 7);

        var owner = new Thing { Map = map };
        Check(RegisterContinuousSource(owner, "fresh", 0, TargetWind(7, 3, .5f)) > 0);
        var inputs = LaunchWind(11);
        inputs.Apply(vx, vz);
        Check(vx[0] == 5 && vz[0] == 5 && vx[1] == 5 && vz[1] == 9);
    }

    // The detached engine samples the last published velocity. Hold the
    // previous result separately until the chosen publication boundary.
    float WindAfterStop(bool publishBeforeStop, bool secondTarget = false)
    {
        Find.TickManager.TicksGame = 0;
        var owner = new Thing { Map = map };
        int id = RegisterContinuousSource(owner, "late stop", 0, TargetWind(4, 0, .5f));
        Check(id > 0);
        var workerX = new float[2];
        LaunchWind(6).Apply(workerX, new float[2]);
        Check(workerX[0] == 3.9375f);
        var published = engine.VelocityX.Read;
        if (publishBeforeStop) published[0] = workerX[0];

        int other = secondTarget ? RegisterContinuousSource(owner, "second stop", 0, TargetWind(-2, 0, .5f)) : 0;
        Find.TickManager.TicksGame = 8;
        Check(UpdateContinuousSource(owner, id, null, default));
        Check(continuousSources[id].LastAppliedTick == 8);
        Check(incomingVelocityXDeltas[0] == (publishBeforeStop ? .046875f : 3f));
        // Both changes sample the same published field. Applying the first
        // delta before computing the second would change the second input.
        if (secondTarget) Check(other > 0 && UnregisterContinuousSource(owner, other));
        if (!publishBeforeStop) published[0] = workerX[0];

        LaunchWind(12).Apply(published, engine.VelocityZ.Read);
        float result = published[0];
        LaunchWind(18).Apply(published, engine.VelocityZ.Read);
        Check(published[0] == result && incomingVelocityXDeltas[0] == 0);
        return result;
    }

    static void CheckBoundedWind()
    {
        new Cases().CheckWindHandoff();
        new Cases().CheckQueuedWind();
        new Cases().CheckWindOrder();
        new Cases().CheckExpiredWind();
        Check(new Cases().WindAfterStop(true) == 3.984375f);
        Check(new Cases().WindAfterStop(false) == 6.9375f);
        Check(new Cases().WindAfterStop(true, true) == -.46875f);
        Check(new Cases().WindAfterStop(false, true) == 5.4375f);
        Console.WriteLine("Witness: stop at tick 8, early/late publication gives 3.984375 / 6.9375, " +
            "with second target -.46875 / 5.4375");
        Console.WriteLine("PASS bounded wind elapsed ownership, post-cut edits, same-tick without replay, expiry, clamping and registry order");
    }
}
