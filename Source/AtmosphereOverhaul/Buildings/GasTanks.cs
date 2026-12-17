using System;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{

    internal static class GasTankMath
    {
                public const float CellColumnMetres = 5f;
                public const float UnitCubicMetres = 2.5f;
                public const float StackOxygenTolerance = 5f;
        public const int TicksPerHour = 2500;
        public const float StandardKPa = 101.325f;

                public static string Hpa(float kPa) => (kPa * 10f).ToString("0");

                public static float StoredKPa(Map map, IntVec3 cell)
        {
            AtmosphereMapComponent atmosphere = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            float pascals;
            return atmosphere != null && atmosphere.TryGetStaticPressurePascals(cell, out pascals) ? pascals / 1000f : StandardKPa;
        }
    }

    public sealed class CompProperties_GasTank : CompProperties
    {
        public float oxygenPercent = 21f;
        public float explodeAboveCelsius = 200f;
        public CompProperties_GasTank() { compClass = typeof(CompGasTank); }
    }

        public sealed class CompGasTank : ThingComp
    {
        public float oxygenPercent = -1f;
                public float tankCelsius = float.NaN;
        public const float ReleaseCoolingCelsius = 20f;
        private const float TankThermalTicks = 10000f;
        private CompProperties_GasTank Props { get { return (CompProperties_GasTank)props; } }

        public override void PostPostMake()
        {
            base.PostPostMake();
            if (oxygenPercent < 0f) oxygenPercent = Props.oxygenPercent;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref oxygenPercent, "oxygenPercent", Props.oxygenPercent);
            Scribe_Values.Look(ref tankCelsius, "tankCelsius", float.NaN);
        }

                public float TankCelsius(Map map, IntVec3 cell)
        {
            if (!float.IsNaN(tankCelsius)) return tankCelsius;
            float celsius;
            if (map != null && AtmosphereInterface.TryGetTemperature(map, cell, out celsius)) return celsius;
            return parent.Spawned ? parent.AmbientTemperature : 20f;
        }

        public override bool AllowStackWith(Thing other)
        {
            CompGasTank o = other.TryGetComp<CompGasTank>();
            return o != null && Mathf.Abs(o.oxygenPercent - oxygenPercent) <= GasTankMath.StackOxygenTolerance;
        }

        public override void PreAbsorbStack(Thing otherStack, int count)
        {
            base.PreAbsorbStack(otherStack, count);
            CompGasTank o = otherStack.TryGetComp<CompGasTank>();
            if (o == null || count <= 0) return;
            int mine = parent.stackCount;
            oxygenPercent = (oxygenPercent * mine + o.oxygenPercent * count) / Mathf.Max(1, mine + count);
            if (!float.IsNaN(o.tankCelsius))
                tankCelsius = float.IsNaN(tankCelsius) ? o.tankCelsius : (tankCelsius * mine + o.tankCelsius * count) / Mathf.Max(1, mine + count);
        }

        public override void PostSplitOff(Thing piece)
        {
            base.PostSplitOff(piece);
            CompGasTank o = piece.TryGetComp<CompGasTank>();
            if (o != null) { o.oxygenPercent = oxygenPercent; o.tankCelsius = tankCelsius; }
        }

        public override string TransformLabel(string label)
        {
            return label + " (" + "AO_GasTankOxygenTag".Translate(oxygenPercent.ToString("0")) + ")";
        }

        public override string CompInspectStringExtra()
        {
            return "AO_GasTankInspect".Translate(oxygenPercent.ToString("0.#"),
                (parent.stackCount * GasTankMath.UnitCubicMetres).ToString("0"));
        }

        private int knownCount;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            knownCount = parent.stackCount;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            if (parent.stackCount > 0) knownCount = parent.stackCount;
            base.PostDeSpawn(map, mode);
        }

        public override void CompTick()
        {
            base.CompTick();
            if (parent.stackCount > 0) knownCount = parent.stackCount;
            if (!parent.Spawned || !parent.IsHashIntervalTick(250)) return;
            float celsius;
            if (!AtmosphereInterface.TryGetTemperature(parent.Map, parent.Position, out celsius)) celsius = parent.AmbientTemperature;
            tankCelsius = float.IsNaN(tankCelsius) ? celsius : tankCelsius + (celsius - tankCelsius) * Mathf.Min(1f, 250f / TankThermalTicks);
            if (celsius < Props.explodeAboveCelsius) return;
            CompExplosive explosive = parent.TryGetComp<CompExplosive>();
            if (explosive != null && !explosive.wickStarted) explosive.StartWick();
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            base.PostDestroy(mode, previousMap);

            if (mode != DestroyMode.KillFinalize || previousMap == null) return;

            int units = parent.stackCount > 0 ? parent.stackCount : knownCount;
            float kPa = Mathf.Max(1f, GasTankMath.StoredKPa(previousMap, parent.Position));
            float volumes = units * GasTankMath.UnitCubicMetres * GasTankMath.StandardKPa / kPa / GasTankMath.CellColumnMetres;
            if (volumes > 0f) AtmosphereInterface.AddVolumeSourceAtTemperature(previousMap, parent.Position, volumes, oxygenPercent,
                TankCelsius(previousMap, parent.Position) - ReleaseCoolingCelsius);
            if (Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Gas tanks burst at " + parent.Position + ": " + units + " units ("
                    + (units * GasTankMath.UnitCubicMetres).ToString("0") + " m³ at normal pressure), stored pressure there "
                    + kPa.ToString("0.0") + " kPa, released " + volumes.ToString("0.0") + " cell-volumes of local air.");
        }
    }

    public sealed class CompProperties_AirCompressor : CompProperties
    {
        public float intakeCubicMetresPerTick = 2f / 60f;
        public float runningWatts = 800f;
        public float idleWatts = 20f;
        public float maxGoalKPa = 150f;
        public ThingDef productDef;
        public bool separateOxygen;
        public ThingDef oxygenProductDef;
        public CompProperties_AirCompressor() { compClass = typeof(CompAirCompressor); }
    }

        public sealed class CompAirCompressor : ThingComp
    {
        private float gasPool;
        private float oxygenPool;
        public float goalKPa = 50f;
        private string status;
        private float lastKPa = GasTankMath.StandardKPa, lastOxygen = 21f;
        private readonly List<IntVec3> intake = new List<IntVec3>();
        private int intakeTick = -100000;
        private CompProperties_AirCompressor Props { get { return (CompProperties_AirCompressor)props; } }
        private ThingDef GasDef { get { return Props.productDef ?? DefDatabase<ThingDef>.GetNamed("AO_AirTank"); } }
        private ThingDef OxygenDef { get { return Props.oxygenProductDef ?? DefDatabase<ThingDef>.GetNamed("AO_OxygenTank"); } }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref gasPool, "gasPoolM3");
            Scribe_Values.Look(ref oxygenPool, "oxygenPoolM3");
            Scribe_Values.Look(ref goalKPa, "goalKPa", 50f);
            Scribe_Values.Look(ref waterPoolKg, "waterPoolKg");
        }
        private float waterPoolKg;

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(10)) return;
            Map map = parent.Map;
            if (intake.Count == 0 || Find.TickManager.TicksGame - intakeTick >= 250) RefreshIntake(map);
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            bool running = Running(power, out status);
            if (power != null) power.PowerOutput = -(running ? Props.runningWatts : Props.idleWatts);
            if (!running) return;

            float swept = Mathf.Max(0f, Props.intakeCubicMetresPerTick) * 10f;
            float captured = swept * lastKPa / GasTankMath.StandardKPa;
            float perCell = swept / GasTankMath.CellColumnMetres / intake.Count;
            for (int n = 0; n < intake.Count; n++)
            {

                float vapor, celsius;
                if (!AtmosphereInterface.TryGetAbsoluteVapor(map, intake[n], out vapor) || vapor < 0f) vapor = 0f;
                float vaporShare = Mathf.Clamp01(vapor * 100f / Mathf.Max(1000f, lastKPa * 1000f));
                AtmosphereInterface.AddVolumeSource(map, intake[n], -perCell * (1f - vaporShare), lastOxygen, 0f);
                if (vapor <= 0f) continue;
                if (!AtmosphereInterface.TryGetTemperature(map, intake[n], out celsius)) celsius = parent.AmbientTemperature;
                float removed = vapor * Mathf.Min(1f, perCell);
                AtmosphereInterface.AddMoistureDelta(map, intake[n], -removed);
                waterPoolKg += removed / WaterMath.HpaCellPerKg(celsius);
            }
            WaterMath.EmitWater(parent, ref waterPoolKg);
            float oxygenShare = Mathf.Clamp01(lastOxygen / 100f);
            if (Props.separateOxygen)
            {
                oxygenPool += captured * oxygenShare;
                gasPool += captured * (1f - oxygenShare);
            }
            else
            {
                gasPool += captured;
                oxygenPool += captured * oxygenShare;
            }
            Output(map);
        }

        private void Output(Map map)
        {
            float unit = GasTankMath.UnitCubicMetres;
            if (Props.separateOxygen)
            {
                for (int guard = 0; guard < 8 && oxygenPool >= unit; guard++)
                {
                    if (!Emit(map, OxygenDef, 100f)) return;
                    oxygenPool -= unit;
                }
                for (int guard = 0; guard < 8 && gasPool >= unit; guard++)
                {
                    if (!Emit(map, GasDef, 0f)) return;
                    gasPool -= unit;
                }
                return;
            }
            for (int guard = 0; guard < 8 && gasPool >= unit; guard++)
            {
                float tag = gasPool > 0f ? Mathf.Clamp(100f * oxygenPool / gasPool, 0f, 100f) : 21f;
                if (!Emit(map, GasDef, tag)) return;
                oxygenPool = Mathf.Max(0f, oxygenPool - tag / 100f * unit);
                gasPool -= unit;
            }
        }

                private bool Emit(Map map, ThingDef def, float oxygenTag)
        {
            Thing unit = ThingMaker.MakeThing(def);
            CompGasTank gas = unit.TryGetComp<CompGasTank>();
            if (gas != null) gas.oxygenPercent = oxygenTag;
            if (GenPlace.TryPlaceThing(unit, parent.Position, map, ThingPlaceMode.Near)) return true;
            if (!unit.Destroyed) unit.Destroy();
            status = "AO_CompressorOutputFull".Translate();
            return false;
        }

                private void RefreshIntake(Map map)
        {
            intake.Clear();
            intakeTick = Find.TickManager.TicksGame;
            foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(parent))
                if (c.InBounds(map) && !c.Impassable(map)) intake.Add(c);
        }

        private bool Running(CompPowerTrader power, out string reason)
        {
            reason = null;
            if (power != null && !power.PowerOn) { reason = "AO_CompressorNoPower".Translate(); return false; }
            Map map = parent.Map;
            if (intake.Count == 0) { reason = "AO_CompressorIntakeBlocked".Translate(); return false; }
            float kPa = 0f, oxygen = 0f;
            for (int n = 0; n < intake.Count; n++)
            {
                kPa += GasTankMath.StoredKPa(map, intake[n]);
                byte o;
                oxygen += AtmosphereInterface.TryGetOxygenPercent(map, intake[n], out o) ? o : 21f;
            }
            lastKPa = kPa / intake.Count;
            lastOxygen = oxygen / intake.Count;
            if (lastKPa <= goalKPa) { reason = "AO_CompressorGoalReached".Translate(GasTankMath.Hpa(lastKPa), GasTankMath.Hpa(goalKPa)); return false; }
            return true;
        }

        public override string CompInspectStringExtra()
        {
            float unit = GasTankMath.UnitCubicMetres;
            string pools = Props.separateOxygen
                ? "AO_PsaPools".Translate((oxygenPool / unit).ToStringPercent("0"), (gasPool / unit).ToStringPercent("0")).ToString()
                : "AO_CompressorPool".Translate((gasPool / unit).ToStringPercent("0")).ToString();
            if (status != null) return status + "\n" + pools;
            float perHour = Mathf.Max(0f, Props.intakeCubicMetresPerTick) * GasTankMath.TicksPerHour * lastKPa / GasTankMath.StandardKPa;
            string rate = Props.separateOxygen
                ? "AO_PsaFilling".Translate((perHour * lastOxygen / 100f / unit).ToString("0.#"),
                    (perHour * (1f - lastOxygen / 100f) / unit).ToString("0.#"), GasTankMath.Hpa(lastKPa), lastOxygen.ToString("0"), GasTankMath.Hpa(goalKPa)).ToString()
                : "AO_CompressorFilling".Translate((perHour / unit).ToString("0"), GasTankMath.Hpa(lastKPa), GasTankMath.Hpa(goalKPa)).ToString();
            return rate + "\n" + pools;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            foreach (Gizmo g in GoalStepGizmos.Pressure(parent, () => goalKPa, v => goalKPa = v, "AO_CompressorGoalTip"))
                yield return g;
        }
    }

        public sealed class Building_GasReleaseSpot : Building_Storage
    {
        public const float MaxRate = 100f;

        public float unitsPerHour = 60f;
        public float goalKPa = 150f;
        public bool releasing = true;
        private float bufferCubicMetres;
        private float bufferOxygen = 21f;
        private float bufferCelsius = 20f;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref unitsPerHour, "unitsPerHour", 60f);
            Scribe_Values.Look(ref goalKPa, "goalKPa", 150f);
            Scribe_Values.Look(ref releasing, "releasing", true);
            Scribe_Values.Look(ref bufferCubicMetres, "bufferCubicMetres");
            Scribe_Values.Look(ref bufferOxygen, "bufferOxygen", 21f);
            Scribe_Values.Look(ref bufferCelsius, "bufferCelsius", 20f);
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || !releasing || !this.IsHashIntervalTick(10)) return;
            float want = Mathf.Clamp(unitsPerHour, 0f, MaxRate) * GasTankMath.UnitCubicMetres * 10f / GasTankMath.TicksPerHour;
            if (want <= 0f) return;

            float kPa = GasTankMath.StoredKPa(Map, Position);
            if (kPa >= goalKPa) return;
            float released = 0f, oxygenSum = 0f;
            for (int guard = 0; guard < 64 && released < want - 1e-6f; guard++)
            {
                if (bufferCubicMetres <= 1e-6f && !TakeUnit()) break;
                float r = Mathf.Min(bufferCubicMetres, want - released);
                released += r;
                oxygenSum += r * bufferOxygen;
                bufferCubicMetres -= r;
            }

            if (released > 0f)
                AtmosphereInterface.AddVolumeSourceAtTemperature(Map, Position,
                    released * GasTankMath.StandardKPa / Mathf.Max(1f, kPa) / GasTankMath.CellColumnMetres, oxygenSum / released,
                    bufferCelsius - CompGasTank.ReleaseCoolingCelsius);
        }

                private bool TakeUnit()
        {
            List<Thing> things = Position.GetThingList(Map);
            for (int n = 0; n < things.Count; n++)
            {
                Thing t = things[n];
                CompGasTank gas = t.TryGetComp<CompGasTank>();
                if (gas == null || t.def.category != ThingCategory.Item) continue;
                float oxygen = gas.oxygenPercent;
                bufferCelsius = gas.TankCelsius(Map, Position);
                Thing one = t.stackCount > 1 ? t.SplitOff(1) : t;
                one.Destroy(DestroyMode.Vanish);
                bufferCubicMetres += GasTankMath.UnitCubicMetres;
                bufferOxygen = oxygen;
                return true;
            }
            return false;
        }

        private int StoredUnits()
        {
            int count = 0;
            List<Thing> things = Position.GetThingList(Map);
            for (int n = 0; n < things.Count; n++)
                if (things[n].def.category == ThingCategory.Item && things[n].TryGetComp<CompGasTank>() != null) count += things[n].stackCount;
            return count;
        }

        public override string GetInspectString()
        {
            string s = base.GetInspectString();
            float kPa = GasTankMath.StoredKPa(Map, Position);
            string state = !releasing ? "AO_ReleaseSpotPaused".Translate().ToString()
                : kPa >= goalKPa ? "AO_ReleaseSpotGoalReached".Translate(GasTankMath.Hpa(kPa), GasTankMath.Hpa(goalKPa)).ToString() : "";
            string line = "AO_ReleaseSpotInspect".Translate(unitsPerHour.ToString("0"), StoredUnits(), state)
                + "\n" + "AO_PressureGoalInspect".Translate(GasTankMath.Hpa(goalKPa));
            return s.NullOrEmpty() ? line : s + "\n" + line;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (Faction != Faction.OfPlayer) yield break;
            yield return new GasSliderGizmo("AO_ReleaseRateTitle".Translate(), "AO_ReleaseRateTip".Translate(),
                () => unitsPerHour / MaxRate, v => unitsPerHour = Mathf.Round(v * MaxRate),
                () => "AO_ReleaseRateBar".Translate(unitsPerHour.ToString("0")));
            foreach (Gizmo g in GoalStepGizmos.Pressure(this, () => goalKPa, v => goalKPa = v, "AO_ReleaseGoalTip"))
                yield return g;
            yield return new Command_Toggle
            {
                defaultLabel = "AO_ReleaseSpotRelease".Translate(),
                defaultDesc = "AO_ReleaseSpotReleaseDesc".Translate(),
                icon = TexCommand.ToggleVent,
                isActive = () => releasing,
                toggleAction = () => { releasing = !releasing; }
            };
        }
    }

        public sealed class GasSliderGizmo : Gizmo_Slider
    {
        private readonly string title, tooltip;
        private readonly Func<float> get;
        private readonly Action<float> set;
        private readonly Func<string> label;
        private static bool dragging;

        public GasSliderGizmo(string title, string tooltip, Func<float> get, Action<float> set, Func<string> label)
        { this.title = title; this.tooltip = tooltip; this.get = get; this.set = set; this.label = label; }

        protected override float Target { get { return Mathf.Clamp01(get()); } set { set(Mathf.Clamp01(value)); } }
        protected override float ValuePercent { get { return Target; } }
        protected override bool IsDraggable { get { return true; } }
        protected override bool DraggingBar { get { return dragging; } set { dragging = value; } }
        protected override int Increments { get { return 100; } }
        protected override string Title { get { return title; } }
        protected override string BarLabel { get { return label(); } }
        protected override string GetTooltip() { return tooltip; }
    }
}
