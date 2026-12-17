using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public struct AtmosphereAirMoverSettings
    {
        public float CubicMetresPerTick;
        public float AirColumnHeightMetres;
        public Vector2 InletDirection;
        public Vector2 OutletDirection;
        public float MaxPressureRisePascals;
        public bool ConditionExhaust;
        public float ExhaustSpeed, ExhaustTemperatureFloor, ExhaustPressureRatio, InletPressureRatio;
        public float ExhaustOxygenPercent, WaterKgPerTick;

        internal void ExposeExhaust()
        {
            Scribe_Values.Look(ref ConditionExhaust, "conditionExhaust");
            Scribe_Values.Look(ref ExhaustSpeed, "exhaustSpeed");
            Scribe_Values.Look(ref ExhaustTemperatureFloor, "exhaustTemperatureFloor");
            Scribe_Values.Look(ref ExhaustPressureRatio, "exhaustPressureRatio");
            Scribe_Values.Look(ref InletPressureRatio, "inletPressureRatio");
            Scribe_Values.Look(ref ExhaustOxygenPercent, "exhaustOxygenPercent");
            Scribe_Values.Look(ref WaterKgPerTick, "waterKgPerTick");
        }

        internal bool Valid
        {
            get { return Finite(CubicMetresPerTick) && CubicMetresPerTick >= 0f
                && Finite(AirColumnHeightMetres) && AirColumnHeightMetres > 0f
                && Finite(MaxPressureRisePascals) && MaxPressureRisePascals >= 0f
                && Finite(InletDirection.x) && Finite(InletDirection.y)
                && Finite(OutletDirection.x) && Finite(OutletDirection.y)
                && (!ConditionExhaust || (Finite(ExhaustSpeed) && ExhaustSpeed >= 0f
                && Finite(ExhaustTemperatureFloor) && Finite(ExhaustPressureRatio) && ExhaustPressureRatio >= 0f
                && Finite(InletPressureRatio) && InletPressureRatio >= 0f
                && Finite(ExhaustOxygenPercent) && ExhaustOxygenPercent >= 0f && ExhaustOxygenPercent <= 100f
                && Finite(WaterKgPerTick) && WaterKgPerTick >= 0f)); }
        }
        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
    }

    public struct AtmosphereAirMoverHandle
    {
        public readonly int MapId;
        public readonly int Id;
        public bool IsValid { get { return Id > 0; } }
        internal AtmosphereAirMoverHandle(int mapId, int id) { MapId = mapId; Id = id; }
        public static readonly AtmosphereAirMoverHandle Invalid = default(AtmosphereAirMoverHandle);
    }

    internal sealed class RegisteredAirMover : IExposable
    {
        public RegisteredAirMover() { }
        public int Id;
        public Thing Owner;
        public string Key;
        public IntVec3 InletOffset, OutletOffset;
        public AtmosphereAirMoverSettings Settings;
        public int LastTick;

        public double ValidUntilTick = double.MaxValue;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Id, "id");
            Scribe_References.Look(ref Owner, "owner");
            Scribe_Values.Look(ref Key, "key");
            Scribe_Values.Look(ref InletOffset, "inletOffset");
            Scribe_Values.Look(ref OutletOffset, "outletOffset");
            Scribe_Values.Look(ref LastTick, "lastTick");
            Scribe_Values.Look(ref ValidUntilTick, "validUntilTick", double.MaxValue);
            Scribe_Values.Look(ref Settings.CubicMetresPerTick, "cubicMetresPerTick");
            Scribe_Values.Look(ref Settings.AirColumnHeightMetres, "airColumnHeightMetres", 5f);
            Scribe_Values.Look(ref Settings.MaxPressureRisePascals, "maxPressureRisePascals", 500f);
            Scribe_Values.Look(ref Settings.InletDirection, "inletDirection");
            Scribe_Values.Look(ref Settings.OutletDirection, "outletDirection");
            Settings.ExposeExhaust();
        }
    }

    internal sealed class AirMoverStep : IExposable
    {
        public AirMoverStep() { }
        public int Inlet, Outlet;
        public float ElapsedTicks;
        public AtmosphereAirMoverSettings Settings;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Inlet, "inlet");
            Scribe_Values.Look(ref Outlet, "outlet");
            Scribe_Values.Look(ref ElapsedTicks, "elapsedTicks");
            Scribe_Values.Look(ref Settings.CubicMetresPerTick, "cubicMetresPerTick");
            Scribe_Values.Look(ref Settings.AirColumnHeightMetres, "airColumnHeightMetres", 5f);
            Scribe_Values.Look(ref Settings.MaxPressureRisePascals, "maxPressureRisePascals", 500f);
            Scribe_Values.Look(ref Settings.InletDirection, "inletDirection");
            Scribe_Values.Look(ref Settings.OutletDirection, "outletDirection");
            Settings.ExposeExhaust();
        }
    }
}
