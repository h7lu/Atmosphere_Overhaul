using MapKind = AtmosphereOverhaul.Simulation.AffineCycleAdmission.MapKind;
using ResourceKind = AtmosphereOverhaul.Simulation.GuardedPortBlock.ResourceKind;

namespace AtmosphereOverhaul.Simulation;

internal sealed class DuctNetwork
{
    internal readonly int Width, Height;
    internal readonly (int Id, int Port)[] Grilles;
    internal readonly int KeyCount = 1;
    internal int[] GrilleKey;

    internal DuctNetwork(int width, int height, int[] ports)
    {
        Width = width;
        Height = height;
        Grilles = ports.Select((port, index) => (index + 1, port)).ToArray();
        GrilleKey = new int[ports.Length];
    }
}

internal static class RestrictedAtmosphericSupport
{
    internal const int MaxCells = 4096;
}

public sealed class LocalAtmosphereSettings
{
    public float TimeStep = .2f, PressureAccelerationScale = 2f, CompressibleSkyCoupling = .2f;
}

public sealed partial class LocalAtmosphereEngine
{
    private readonly int Width, Height, Size;
    private readonly float[] ObstacleMask, RoofMask, FaceOpenX, FaceOpenZ;
    private bool airMoverConnectivityDirty = true;
    private int airMoverConnectivityStamp;
    private int[] airMoverComponents;
    private readonly List<bool> airMoverOpenComponents = new();
    private bool ChokeOn => true;
    private bool chokeAny;
    private float[] chokeX, chokeZ, chokeSky;
    private sealed class VentCells
    {
        internal int Count;
        internal bool[] AxisX;
        internal int[] Face;
        internal float[] Conductance;
    }
    private VentCells Vents;

    private static float CompressibleStorageCoefficient(float dt, float h) => 1.2f / (dt * dt * h) / 101325f;
    private bool CoupledCoarseInterior(int c) => c % Width > 0 && c % Width < Width - 1 && c / Width > 0 && c / Width < Height - 1;
    private void RequireBoundedSupportBudget(DuctNetwork net, MapKind kind) =>
        RequireBoundedSupportBudget(net, kind, new LocalAtmosphereSettings());

    private LocalAtmosphereEngine(int width = 72, int height = 68)
    {
        Width = width;
        Height = height;
        Size = width * height;
        ObstacleMask = new float[Size];
        RoofMask = new float[Size];
        FaceOpenX = new float[Size];
        FaceOpenZ = new float[Size];
        airMoverComponents = new int[Size];
    }

    private void EnsureAirMoverConnectivity() => throw new Exception("Preflight settled live connectivity");

    private int Cell(int x, int z) => z * Width + x;

    private int Air(int x, int z, bool roofed = true)
    {
        int c = Cell(x, z);
        ObstacleMask[c] = 1f;
        RoofMask[c] = roofed ? 1f : 0f;
        airMoverConnectivityDirty = true;
        return c;
    }

    private void Join(int first, int second, bool open = true)
    {
        if (second == first + 1 && first / Width == second / Width)
            FaceOpenX[first] = open ? 1f : 0f;
        else if (second == first + Width)
            FaceOpenZ[first] = open ? 1f : 0f;
        else throw new Exception("Fixture used non-adjacent cells");
        airMoverConnectivityDirty = true;
    }

    private int Room(int x, int z, int width = 2, int height = 2)
    {
        for (int row = z; row < z + height; row++)
            for (int col = x; col < x + width; col++)
            {
                int c = Air(col, row);
                if (col > x) Join(c - 1, c);
                if (row > z) Join(c - Width, c);
            }
        return Cell(x, z);
    }

    private int Exterior(int z, bool roofed = false)
    {
        int edge = Air(0, z, false), port = Air(1, z, roofed);
        Join(edge, port);
        return port;
    }

    private void PublishFixtureConnectivity()
    {
        Array.Clear(airMoverComponents);
        airMoverOpenComponents.Clear();
        airMoverOpenComponents.Add(false);
        var queue = new Queue<int>();
        for (int seed = 0; seed < Size; seed++)
        {
            if (ObstacleMask[seed] == 0f || airMoverComponents[seed] != 0) continue;
            int component = airMoverOpenComponents.Count;
            bool touchesEdge = false;
            airMoverComponents[seed] = component;
            queue.Enqueue(seed);
            while (queue.TryDequeue(out int c))
            {
                int x = c % Width, z = c / Width;
                touchesEdge |= x == 0 || x == Width - 1 || z == 0 || z == Height - 1;
                if (x > 0 && FaceOpenX[c - 1] > 0f) Add(c - 1);
                if (x < Width - 1 && FaceOpenX[c] > 0f) Add(c + 1);
                if (z > 0 && FaceOpenZ[c - Width] > 0f) Add(c - Width);
                if (z < Height - 1 && FaceOpenZ[c] > 0f) Add(c + Width);
            }
            airMoverOpenComponents.Add(touchesEdge);

            void Add(int c)
            {
                if (ObstacleMask[c] == 0f || airMoverComponents[c] != 0) return;
                airMoverComponents[c] = component;
                queue.Enqueue(c);
            }
        }
        airMoverConnectivityDirty = false;
        airMoverConnectivityStamp++;
    }

    private DuctNetwork Duct(params int[] ports) => new(Width, Height, ports);

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
    }

    private static void RejectBudget(Action action, ResourceKind kind, int actual, int limit)
    {
        try { action(); }
        catch (GuardedPortBlock.ResourceLimitException e)
        {
            Check(e.Kind == kind && e.Actual == actual && e.Limit == limit, e.Message);
            return;
        }
        throw new Exception($"Expected {kind} limit at {actual} > {limit}");
    }

    private static void RejectDomain(Action action, string reason)
    {
        try { action(); }
        catch (InvalidOperationException e) when (e is not GuardedPortBlock.ResourceLimitException)
        {
            Check(e.Message.Contains(reason, StringComparison.Ordinal), e.Message);
            return;
        }
        throw new Exception($"Expected domain rejection for {reason}");
    }

    private static void PassageAndGroupLimit()
    {
        var map = new LocalAtmosphereEngine();
        int left = map.Room(2, 2), right = map.Room(5, 2), passage = map.Air(4, 2);
        map.Join(left + 1, passage);
        map.Join(passage, right);
        // Both grilles occupy one enclosure. The passage still creates its own aggregate.
        var net = map.Duct(left, right);
        for (int i = 0; i < GuardedPortBlock.MaxCoarseGroups - 3; i++) map.Air(2 + 2 * (i % 30), 8 + 2 * (i / 30));
        map.PublishFixtureConnectivity();
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);
        map.RequireBoundedSupportBudget(map.Duct(left, left), MapKind.PassivePair);
        int group = map.aggregateOf[passage];
        Check(map.enclosureOf[left] == map.enclosureOf[right] && map.aggregateCount[group] == 1
              && group != map.aggregateOf[left] && group != map.aggregateOf[right], "Passage partition");
        map.Air(66, 8);
        RejectBudget(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair), ResourceKind.CoarseGroups,
            GuardedPortBlock.MaxCoarseGroups + 1, GuardedPortBlock.MaxCoarseGroups);
    }

    private static void CellLimit()
    {
        var map = new LocalAtmosphereEngine();
        var net = map.Duct(map.Room(3, 2, 64, 64), map.Exterior(3));
        map.PublishFixtureConnectivity();
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);
        map.Air(69, 3);
        RejectBudget(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair), ResourceKind.CoarseCells, 4097, 4096);
    }

    private static void UnrelatedIneligibleRooms()
    {
        var map = new LocalAtmosphereEngine();
        var net = map.Duct(map.Room(2, 2), map.Exterior(2));
        for (int i = 0; i < GuardedPortBlock.MaxCoarseGroups - 1; i++) map.Air(4 + 2 * (i % 30), 15 + 2 * (i / 30));
        map.Room(35, 2, 3, 3);
        int hole = map.Air(36, 3, false);
        map.Room(1, 11);
        map.Join(map.Air(0, 11, false), map.Cell(1, 11));
        map.PublishFixtureConnectivity();
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);
        Check(map.enclosureHole[hole] && map.enclosureOf[hole] != 0, "Roof hole was not part of the enclosure");
        map.Air(36, 3);
        RejectBudget(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair), ResourceKind.CoarseGroups,
            GuardedPortBlock.MaxCoarseGroups + 1, GuardedPortBlock.MaxCoarseGroups);

        var large = new LocalAtmosphereEngine();
        var smallDuct = large.Duct(large.Room(2, 2), large.Exterior(2));
        int largeRoom = large.Room(6, 2, 65, 64);
        large.PublishFixtureConnectivity();
        large.RequireBoundedSupportBudget(smallDuct, MapKind.PassivePair);
        Check(large.enclosureCount[large.enclosureOf[largeRoom]] == 4160, "Large closed room fixture");
    }

    private static void IncompleteClosedDuct()
    {
        var map = new LocalAtmosphereEngine();
        int port = map.Room(3, 2), tail = map.Air(5, 2, false);
        map.Join(port + 1, tail);
        int exterior = map.Exterior(2);
        map.PublishFixtureConnectivity();
        RejectDomain(() => map.RequireBoundedSupportBudget(map.Duct(port, exterior), MapKind.PassivePair),
            "Partial bounded duct enclosure");
        RejectDomain(() => map.RequireBoundedSupportBudget(map.Duct(tail, exterior), MapKind.PassivePair),
            "Missing complete bounded duct enclosure");
    }

    private static void StagedFanAndDirtyEdge()
    {
        var map = new LocalAtmosphereEngine();
        int first = map.Room(3, 2), second = map.Room(6, 2), third = map.Room(9, 2);
        int edgePort = map.Exterior(2, true), edge = map.Cell(0, 2);
        var net = map.Duct(first, second, edgePort, third);
        map.PublishFixtureConnectivity();
        map.RequireBoundedSupportBudget(net, MapKind.StagedFan);
        RejectDomain(() => map.RequireBoundedSupportBudget(map.Duct(first, second, edgePort, first + 1), MapKind.StagedFan),
            "Bounded duct support count changed");

        int stamp = map.airMoverConnectivityStamp, component = map.airMoverComponents[edgePort];
        map.Join(edge, edgePort, false);
        RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.StagedFan), "Bounded duct support count changed");
        Check(map.airMoverConnectivityDirty && map.airMoverConnectivityStamp == stamp
              && map.airMoverComponents[edgePort] == component && map.airMoverOpenComponents[component],
            "Preflight changed the resident connectivity cache");
        map.Join(edge, edgePort);
        map.RequireBoundedSupportBudget(net, MapKind.StagedFan);
        Check(map.airMoverConnectivityDirty && map.airMoverConnectivityStamp == stamp, "Dirty graph was marked settled");
    }

    private static void ReceiverCells()
    {
        var map = new LocalAtmosphereEngine();
        int inside = map.Room(3, 2), outside = map.Exterior(2);
        var net = map.Duct(inside, outside);
        map.PublishFixtureConnectivity();
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);
        foreach (float invalidMask in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
        {
            map.ObstacleMask[outside] = invalidMask;
            RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair),
                "Missing or blocked bounded gas receiver cell");
        }
        map.ObstacleMask[outside] = .5f;
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);

        foreach (int invalidKey in new[] { -1, net.KeyCount })
        {
            net.GrilleKey[1] = invalidKey;
            RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair), "Invalid bounded grille key");
        }
        net.GrilleKey = new int[1];
        RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair), "Missing bounded receiver geometry");
        RejectDomain(() => map.RequireBoundedSupportBudget(map.Duct(inside, map.Cell(0, 2)), MapKind.PassivePair),
            "Invalid bounded grille cell");
        RejectDomain(() => map.RequireBoundedSupportBudget(map.Duct(inside, map.Size), MapKind.PassivePair),
            "Invalid bounded grille cell");
        net.GrilleKey = new int[2];
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair);
    }

    private static void InitialInteriorCoverage()
    {
        var map = new LocalAtmosphereEngine();
        int port = map.Room(3, 2, 3, 3), hole = map.Air(4, 3, roofed: false), exterior = map.Exterior(2);
        var net = map.Duct(port, exterior);
        var settings = new LocalAtmosphereSettings { CompressibleSkyCoupling = 10f };
        RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair, settings), "interior group coverage");
        map.RequireBoundedSupportBudget(map.Duct(hole, exterior), MapKind.PassivePair, settings);

        settings.CompressibleSkyCoupling = 3f;
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair, settings);
        map.Vents = new VentCells { Count = 1, AxisX = new[] { true }, Face = new[] { hole - 1, hole }, Conductance = new[] { .25f, .25f } };
        RejectDomain(() => map.RequireBoundedSupportBudget(net, MapKind.PassivePair, settings), "interior group coverage");
        Check(map.FaceOpenX[hole - 1] == 1f && map.FaceOpenX[hole] == 1f, "Preflight changed vent faces");
        map.chokeX = Enumerable.Repeat(1f, map.Size).ToArray();
        map.chokeZ = (float[])map.chokeX.Clone();
        map.chokeSky = (float[])map.chokeX.Clone();
        map.chokeAny = true;
        map.chokeSky[hole] = .5f;
        map.RequireBoundedSupportBudget(net, MapKind.PassivePair, settings);
        Check(map.chokeSky[hole] == .5f && map.airMoverConnectivityDirty, "Preflight changed the represented choke or connectivity");
    }

    private static void Main()
    {
        PassageAndGroupLimit();
        CellLimit();
        UnrelatedIneligibleRooms();
        IncompleteClosedDuct();
        StagedFanAndDirtyEdge();
        ReceiverCells();
        InitialInteriorCoverage();
        Console.WriteLine("Bounded support preflight: 7 case groups passed");
    }
}
