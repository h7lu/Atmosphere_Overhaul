using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;

partial class Cases
{
    static void CheckProjectionDebt()
    {
        const int a = ProjectionDebtEngine.CellA, b = ProjectionDebtEngine.CellB;
        var uninterrupted = new ProjectionDebtEngine();
        uninterrupted.ApplySingleWall(); // The wall runs after the previous projection has finalized.
        var restored = new ProjectionDebtEngine(uninterrupted, wall: false, heat: false);
        using (var bytes = new MemoryStream())
        using (var writer = new BinaryWriter(bytes))
        {
            Require(uninterrupted.WritePendingProjection(writer) && bytes.Length == 28, "sparse projection input");
            var encoded = bytes.ToArray();
            void Reject(int offset, int value)
            {
                var bad = (byte[])encoded.Clone();
                BitConverter.GetBytes(value).CopyTo(bad, offset);
                using (var reader = new BinaryReader(new MemoryStream(bad)))
                {
                    try { restored.ReadPendingProjection(reader); }
                    catch (InvalidDataException) { Require(restored.CanReceiveProjection(), "staged refusal"); return; }
                    throw new InvalidOperationException("Accepted malformed projection data.");
                }
            }
            Reject(0, 3);
            Reject(4, -1);
            Reject(16, a);
            Reject(8, BitConverter.SingleToInt32Bits(float.NaN));
            Reject(24, BitConverter.SingleToInt32Bits(float.PositiveInfinity));
            using (var reader = new BinaryReader(new MemoryStream(encoded)))
            {
                var staged = restored.ReadPendingProjection(reader);
                Require(restored.CanReceiveProjection() && !uninterrupted.CanReceiveProjection(), "receiver ownership");
                restored.InstallPendingProjection(staged);
                Require(!restored.CanReceiveProjection(), "no overwrite");
            }
        }
        var visibleOnly = new ProjectionDebtEngine(uninterrupted, wall: false, heat: false);
        var wallOnly = new ProjectionDebtEngine(uninterrupted, wall: true, heat: false);
        var heatOnly = new ProjectionDebtEngine(uninterrupted, wall: false, heat: true);
        var combined = new ProjectionDebtEngine(uninterrupted, wall: true, heat: false);
        combined.MergeThermalIntoWall(uninterrupted);

        // Independent arithmetic for a 6-tick wall with unit conductances and two sealed cells.
        double leak = 6 * 0.00008 * 2000 / 100000;
        double heat = 6 * 0.00017 * 30;
        double expansionA = heat / 283.15 * 1.016;
        double expansionB = -heat / 313.15 * 0.996;
        Near(uninterrupted.PendingWall(a), -leak, 1e-10);
        Near(uninterrupted.PendingWall(b), leak, 1e-10);
        Near(uninterrupted.PendingHeat(a), expansionA, 1e-10);
        Near(uninterrupted.PendingHeat(b), expansionB, 1e-10);
        Near(uninterrupted.TemperatureAt(a), 10 + heat, 1e-6);
        Near(uninterrupted.TemperatureAt(b), 40 - heat, 2e-6);
        Near(uninterrupted.VaporAt(a), 7 * (1 - leak), 3e-7);
        Near(uninterrupted.VaporAt(b), 7 * leak, 1e-10);

        var full = uninterrupted.NextProjection();
        var resumed = restored.NextProjection();
        var lost = visibleOnly.NextProjection();
        var noHeat = wallOnly.NextProjection();
        var noWall = heatOnly.NextProjection();
        var merged = combined.NextProjection();
        foreach (int i in new[] { a, b })
        {
            double wall = i == a ? -leak : leak;
            double thermal = i == a ? expansionA : expansionB;
            Require(full.rhs[i] == resumed.rhs[i] && full.heat[i] == resumed.heat[i], "exact restore");
            Near(full.rhs[i], (wall + thermal) / 0.4, 1e-9);
            Near(noHeat.rhs[i], wall / 0.4, 1e-9);
            Near(noWall.rhs[i], thermal / 0.4, 1e-9);
            Near(merged.rhs[i], full.rhs[i], 1e-9);
            Near(full.heat[i], thermal, 1e-10);
            Require(noWall.heat[i] == full.heat[i] && lost.rhs[i] == 0f && lost.heat[i] == 0f &&
                noHeat.heat[i] == 0f && merged.heat[i] == 0f, "thermal store input remains separate");
            // With no open faces, the pressure equation is alpha * (p - pn) = rhs.
            // The Pa change is rhs / (alpha * toSolver), with dt=.2, h=1 and acceleration=2.
            Console.WriteLine(FormattableString.Invariant($"Projection debt at cell {i}: leak={wall:G8}, expansion={thermal:G8}, rhs={full.rhs[i]:G8}"));
            Console.WriteLine(FormattableString.Invariant($"  isolated pressure change={100000 * 0.4 * full.rhs[i]:F6} Pa, thermal store input={100000 * full.heat[i]:F6} Pa"));
        }
        Require(restored.CanReceiveProjection() && uninterrupted.CanReceiveProjection(), "both consumed");
        var subsequent = uninterrupted.NextProjection();
        var subsequentRestore = restored.NextProjection();
        Require(subsequent.rhs.All(v => v == 0f) && subsequent.heat.All(v => v == 0f) &&
            subsequentRestore.rhs.All(v => v == 0f) && subsequentRestore.heat.All(v => v == 0f), "no replay");
        Console.WriteLine("PASS wall projection debt: exact restore, losses by plane, combined RHS loses thermal input, no RHS replay");

        // A new accepted heat impulse also uses a sealed-room mean cached before wall heating.
        var withOffer = new ProjectionDebtEngine();
        withOffer.ApplySingleWall();
        var freshMean = new ProjectionDebtEngine(withOffer, wall: true, heat: true);
        var retainedMean = new ProjectionDebtEngine(withOffer, wall: true, heat: true);
        retainedMean.CopyComponentMean(withOffer);
        var liveOffer = withOffer.NextProjection(10f);
        var freshOffer = freshMean.NextProjection(10f);
        var retainedOffer = retainedMean.NextProjection(10f);
        double scaleErrorPa = 100000d * (liveOffer.heat[a] - freshOffer.heat[a]);
        Near(scaleErrorPa, 100000 * 10 * 1.016 * (1 / 283.15 - 1 / (283.15 + heat)), 5e-4);
        Near(100000d * 0.4 * (liveOffer.rhs[a] - freshOffer.rhs[a]), scaleErrorPa, 5e-4);
        Require(liveOffer.rhs.SequenceEqual(retainedOffer.rhs) && liveOffer.heat.SequenceEqual(retainedOffer.heat),
            "exact fresh heat accounting with retained component mean");
        Console.WriteLine(FormattableString.Invariant($"A 10 C next-cut heat impulse with a rebuilt room mean changed both source and thermal store input by {scaleErrorPa:F6} Pa equivalent"));

        void Require(bool condition, string context)
        {
            if (!condition) throw new InvalidOperationException("Projection debt: " + context);
        }

        void Near(double actual, double expected, double tolerance)
        {
            if (Math.Abs(actual - expected) > tolerance || !double.IsFinite(actual))
                throw new InvalidOperationException($"Projection debt expected {expected:R}, got {actual:R}");
        }
    }

    // Wall production, thermal bookkeeping and the next RHS setup are linked by the runner.
    sealed partial class ProjectionDebtEngine
    {
        internal const int CellA = 6, CellB = 8;
        const int Width = 5, Height = 3, Size = Width * Height;
        const bool compressibleActive = true;
        const float AmbientSurfacePressurePa = 100000f;
        readonly float[] FaceOpenX = new float[Size], FaceOpenZ = new float[Size];
        readonly float[] ObstacleMask = new float[Size], RoofMask = new float[Size];
        readonly float[] StoredPressurePa = new float[Size], externalDivergence = new float[Size];
        readonly Field Temperature = new Field(), Moisture = new Field();
        readonly OxygenField Oxygen = new OxygenField();
        readonly int[] airMoverComponents = new int[Size];
        readonly List<int> airMoverComponentStart = new List<int> { 0, 0, 1 };
        readonly int[] airMoverComponentCount = { 0, 1, 1 }, airMoverComponentCells = { CellA, CellB };
        readonly bool[] airMoverOpenComponents = new bool[3], airMoverSkyComponents = new bool[3];

        internal ProjectionDebtEngine()
        {
            ObstacleMask[CellA] = ObstacleMask[CellB] = RoofMask[CellA] = RoofMask[CellB] = 1f;
            airMoverComponents[CellA] = 1;
            airMoverComponents[CellB] = 2;
            StoredPressurePa[CellA] = 1600f;
            StoredPressurePa[CellB] = -400f;
            Temperature.Read[CellA] = 10f;
            Temperature.Read[CellB] = 40f;
            Moisture.Read[CellA] = 7f;
            Oxygen.Read[CellA] = Oxygen.Read[CellB] = 21;
        }

        internal ProjectionDebtEngine(ProjectionDebtEngine saved, bool wall, bool heat) : this()
        {
            saved.Temperature.Read.CopyTo(Temperature.Read, 0);
            saved.Moisture.Read.CopyTo(Moisture.Read, 0);
            saved.Oxygen.Read.CopyTo(Oxygen.Read, 0);
            saved.StoredPressurePa.CopyTo(StoredPressurePa, 0);
            if (wall)
            {
                wallLeakVolume = (float[])saved.wallLeakVolume.Clone();
                wallLeakAny = wallLeakVolume.Any(v => v != 0f);
            }
            if (heat)
            {
                thermalExpansion = (float[])saved.thermalExpansion.Clone();
                thermalExpansionAny = thermalExpansion.Any(v => v != 0f);
            }
        }

        internal void ApplySingleWall()
        {
            WallLeak = new WallLeakPairs
            {
                Count = 1, A = new[] { CellA }, B = new[] { CellB },
                AirConductance = new[] { 1f }, HeatConductance = new[] { 1f }
            };
            ApplyWallLeakage(6);
        }

        internal float PendingWall(int i) => wallLeakVolume[i];
        internal float PendingHeat(int i) => thermalExpansion[i];
        internal float TemperatureAt(int i) => Temperature.Read[i];
        internal float VaporAt(int i) => Moisture.Read[i];

        internal void MergeThermalIntoWall(ProjectionDebtEngine saved)
        {
            for (int i = 0; i < Size; i++) wallLeakVolume[i] += saved.thermalExpansion[i];
        }

        internal void CopyComponentMean(ProjectionDebtEngine saved)
        {
            componentMeanDirty = saved.componentMeanDirty;
            componentMeanKelvin = (float[])saved.componentMeanKelvin.Clone();
        }

        internal (float[] rhs, float[] heat) NextProjection(float heatInput = 0f)
        {
            var settings = new LocalAtmosphereSettings();
            if (heatInput != 0f)
            {
                var delta = new float[Size];
                delta[CellA] = heatInput;
                ApplyTemperatureDeltas(delta, 1f);
            }
            Array.Clear(externalDivergence, 0, Size);
            // The same order as ProjectAndFinalize. Prior storage clears thermalStep.
            AddThermalExpansionSources(settings);
            AddWallLeakSources(settings);
            var rhs = new float[Size];
            float h = settings.PressureAccelerationScale * 0.5f;
            float toSolver = settings.TimeStep / (settings.PressureAccelerationScale * 1.2f);
            float alphaBase = 1.2f / (settings.TimeStep * settings.TimeStep * h) / AtmosphereColorUtility.StandardPressurePascals;
            CompressibleSetupPass(new float[Size], new float[Size], new float[Size], new float[Size],
                new float[Size], rhs, StoredPressurePa, alphaBase, 0f, toSolver, h);
            var heat = thermalStep == null ? new float[Size] : (float[])thermalStep.Clone();
            if (thermalStep != null) Array.Clear(thermalStep, 0, Size);
            return (rhs, heat);
        }

        void EnsureAirMoverConnectivity() { } // The two components above have no open faces.
        void AddTemperatureDelta(int i, float delta) => Temperature.Read[i] += delta;
        void AddOxygenPercent(int i, float delta) => throw new InvalidOperationException("Unexpected oxygen gradient");
        bool TryBurstCompressibleSetup(float[] vx, float[] vz, float[] alpha, float[] beta, float[] pn,
            float[] rhs, float[] stored, float alphaBase, float sky, float toSolver, float h, int first, int last) => false;

        sealed class Field { public readonly float[] Read = new float[Size]; }
        sealed class OxygenField { public readonly byte[] Read = new byte[Size]; }
        sealed class LocalAtmosphereSettings { public float TimeStep => 0.2f; public float PressureAccelerationScale => 2f; }
        static class Mathf
        {
            public static float Min(float a, float b) => MathF.Min(a, b);
            public static float Max(float a, float b) => MathF.Max(a, b);
            public static float Abs(float a) => MathF.Abs(a);
        }
        sealed class AtmosphereMapComponent
        {
            public static AtmosphereMapComponent B10WallAuditOwner(ProjectionDebtEngine _) => null;
            public void B10WallAuditLine(StringBuilder rows, string kind, int pair, int cell, float proposal,
                float before, float after, float pending, float denominator, float mask) => throw new NotSupportedException();
            public void B10AppendWallAudit(StringBuilder rows) => throw new NotSupportedException();
        }
    }
}
