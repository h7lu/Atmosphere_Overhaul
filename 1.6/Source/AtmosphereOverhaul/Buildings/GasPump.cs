using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Buildings
{
    public sealed class CompProperties_GasPump : CompProperties
    {
        public float storeUnits = 20f;

        public float unitsPerHour = 6f;
        public float runningWatts = 150f;
        public float idlePowerFactor = 0.1f;
        public CompProperties_GasPump() { compClass = typeof(CompGasPump); }
    }

        public sealed class CompGasPump : ThingComp
    {
        private const int Interval = 10;
        private const float PressureToleranceKPa = 1f, PressureRampKPa = 2f;
        private const float OxygenTolerance = 0.5f, OxygenRamp = 2f;
        public const float HaulBand = 0.25f;
        public const float OxygenTankThreshold = 50f;

        public float goalKPa = GasTankMath.StandardKPa;
        public float goalOxygen = 21f;
        public bool autoHaul = true;
        public float inertTarget = 0.5f, oxygenTarget = 0.5f;
        private float inertM3, oxygenM3;
        private float waterPoolKg;
        private string status;
        private float lastKPa = -1f, lastOxygen = 21f;

        private CompProperties_GasPump Props { get { return (CompProperties_GasPump)props; } }
        public float CapacityM3 { get { return Props.storeUnits * GasTankMath.UnitCubicMetres; } }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref goalKPa, "goalKPa", GasTankMath.StandardKPa);
            Scribe_Values.Look(ref goalOxygen, "goalOxygen", 21f);
            Scribe_Values.Look(ref autoHaul, "autoRefill", true);
            Scribe_Values.Look(ref inertTarget, "inertTarget", 0.5f);
            Scribe_Values.Look(ref oxygenTarget, "oxygenTarget", 0.5f);
            float inert = inertM3, oxygen = oxygenM3;
            Scribe_Values.Look(ref inert, "inertM3", -1f);
            Scribe_Values.Look(ref oxygen, "oxygenM3", -1f);
            Scribe_Values.Look(ref waterPoolKg, "waterPoolKg");
            if (Scribe.mode != LoadSaveMode.LoadingVars) return;
            if (inert >= 0f) { inertM3 = inert; oxygenM3 = Mathf.Max(0f, oxygen); return; }

            float airM3 = 0f, airOxygen = 21f, oxyM3 = 0f, oxyOxygen = 100f;
            Scribe_Values.Look(ref airM3, "airM3");
            Scribe_Values.Look(ref airOxygen, "airOxygen", 21f);
            Scribe_Values.Look(ref oxyM3, "oxyM3");
            Scribe_Values.Look(ref oxyOxygen, "oxyOxygen", 100f);
            oxygenM3 = Mathf.Min(CapacityM3, airM3 * airOxygen / 100f + oxyM3 * oxyOxygen / 100f);
            inertM3 = Mathf.Min(CapacityM3, airM3 * (1f - airOxygen / 100f) + oxyM3 * (1f - oxyOxygen / 100f));
        }

        public float StoredM3(bool oxygen) { return oxygen ? oxygenM3 : inertM3; }
        public float Fill(bool oxygen) { return StoredM3(oxygen) / Mathf.Max(0.01f, CapacityM3); }
        public float Target(bool oxygen) { return oxygen ? oxygenTarget : inertTarget; }

                public bool WantsRefill(bool oxygen, bool forced)
        {
            if (CapacityM3 - StoredM3(oxygen) < GasTankMath.UnitCubicMetres) return false;
            return forced ? Fill(oxygen) < Target(oxygen) : autoHaul && Fill(oxygen) < Target(oxygen) - HaulBand;
        }

                public bool WantsEmpty(bool oxygen, bool forced)
        {
            if (UnitsAboveTarget(oxygen) < 1) return false;
            return forced || (autoHaul && Fill(oxygen) > Target(oxygen) + HaulBand);
        }

        public int UnitsAboveTarget(bool oxygen)
        {
            return Mathf.FloorToInt((StoredM3(oxygen) - Target(oxygen) * CapacityM3) / GasTankMath.UnitCubicMetres + 1e-3f);
        }

                public int UnitsThatFit(float tankOxygenPercent)
        {
            float x = Mathf.Clamp01(tankOxygenPercent / 100f), unit = GasTankMath.UnitCubicMetres;
            float byInert = x < 1f ? (CapacityM3 - inertM3) / (unit * (1f - x)) : float.MaxValue;
            float byOxygen = x > 0f ? (CapacityM3 - oxygenM3) / (unit * x) : float.MaxValue;
            return Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(byInert, byOxygen) + 1e-3f));
        }

                public int Deposit(Thing tanks)
        {
            CompGasTank gas = tanks != null ? tanks.TryGetComp<CompGasTank>() : null;
            if (gas == null) return 0;
            int units = Mathf.Min(tanks.stackCount, UnitsThatFit(gas.oxygenPercent));
            float m3 = units * GasTankMath.UnitCubicMetres, x = Mathf.Clamp01(gas.oxygenPercent / 100f);
            oxygenM3 += m3 * x;
            inertM3 += m3 * (1f - x);
            return units;
        }

                public Thing Withdraw(bool oxygen, int units)
        {
            units = Mathf.Min(units, Mathf.FloorToInt(StoredM3(oxygen) / GasTankMath.UnitCubicMetres + 1e-3f));
            if (units < 1) return null;
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(oxygen ? "AO_OxygenTank" : "AO_AirTank");
            if (def == null) return null;
            Thing tank = ThingMaker.MakeThing(def);
            tank.stackCount = Mathf.Min(units, def.stackLimit);
            CompGasTank gas = tank.TryGetComp<CompGasTank>();
            if (gas != null) gas.oxygenPercent = oxygen ? 100f : 0f;
            float m3 = tank.stackCount * GasTankMath.UnitCubicMetres;
            if (oxygen) oxygenM3 = Mathf.Max(0f, oxygenM3 - m3); else inertM3 = Mathf.Max(0f, inertM3 - m3);
            return tank;
        }

        private static float Ramp(float excess, float ramp) { return Mathf.Clamp01(excess / ramp); }

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(Interval)) return;
            if (FacilityMath.Atmosphere(parent) == null) return;
            Map map = parent.Map;
            IntVec3 cell = parent.Position;
            CompPowerTrader power = parent.GetComp<CompPowerTrader>();
            float p = GasTankMath.StoredKPa(map, cell);
            byte o;
            float x = AtmosphereInterface.TryGetOxygenPercent(map, cell, out o) ? o : 21f;
            lastKPa = p;
            lastOxygen = x;
            if (power != null && !power.PowerOn) { status = "AO_GasPumpNoPower".Translate(); return; }
            status = null;
            WaterMath.EmitWater(parent, ref waterPoolKg);

            float budget = Props.unitsPerHour * GasTankMath.UnitCubicMetres * Interval / GasTankMath.TicksPerHour;
            float captureBudget = budget * Mathf.Clamp01(p / GasTankMath.StandardKPa);
            float share = Mathf.Clamp01(x / 100f);
            float captureRoom = CaptureRoom(share);

            float releaseInert = 0f, releaseOxygen = 0f, capture = 0f;
            if (p < goalKPa - PressureToleranceKPa)
            {
                float want = Ramp(goalKPa - PressureToleranceKPa - p, PressureRampKPa) * budget;
                float s = Mathf.Clamp01((goalOxygen + 2f * (goalOxygen - x)) / 100f);

                float limit = Mathf.Min(s < 1f ? inertM3 / (1f - s) : float.MaxValue, s > 0f ? oxygenM3 / s : float.MaxValue);
                float r = Mathf.Min(want, limit);
                releaseInert = r * (1f - s);
                releaseOxygen = r * s;
                if (r < want * 0.5f) status = "AO_GasPumpStoresEmpty".Translate();
            }
            else if (p > goalKPa + PressureToleranceKPa)
            {
                float want = Ramp(p - goalKPa - PressureToleranceKPa, PressureRampKPa) * captureBudget;
                capture = Mathf.Min(want, captureRoom);
                if (capture < want * 0.5f) status = "AO_GasPumpOutputFull".Translate();
            }

            float pressureCapture = capture;
            float dx = x - goalOxygen;
            if (Mathf.Abs(dx) > OxygenTolerance)
            {
                bool dilute = dx > 0f;
                float want = Ramp(Mathf.Abs(dx) - OxygenTolerance, OxygenRamp) * budget * 0.5f;
                float e = Mathf.Min(want, Mathf.Max(0f, budget - releaseInert - releaseOxygen),
                    Mathf.Max(0f, captureBudget - capture), Mathf.Max(0f, CaptureRoom(share) - capture),
                    dilute ? inertM3 - releaseInert : oxygenM3 - releaseOxygen);
                if (e > 0f)
                {
                    if (dilute) releaseInert += e; else releaseOxygen += e;
                    capture += e;
                }
                else if (want > 0f && status == null)
                    status = (dilute ? "AO_GasPumpCannotDilute" : "AO_GasPumpCannotEnrich").Translate();
            }

            float gas = releaseInert + releaseOxygen;
            if (gas > 0f)
            {
                if (AtmosphereInterface.AddVolumeSourceAtTemperature(map, cell,
                    gas * GasTankMath.StandardKPa / Mathf.Max(1f, p) / GasTankMath.CellColumnMetres, 100f * releaseOxygen / gas,
                    FacilityMath.Celsius(map, cell, parent) - CompGasTank.ReleaseCoolingCelsius))
                {
                    inertM3 = Mathf.Max(0f, inertM3 - releaseInert);
                    oxygenM3 = Mathf.Max(0f, oxygenM3 - releaseOxygen);
                }
                else
                {
                    gas = 0f;
                    capture = pressureCapture;
                }
            }
            if (capture > 0f) PumpOut(map, cell, capture, p, share);
            if (power != null)
                power.PowerOutput = -(gas > 0f || capture > 0f ? Props.runningWatts : Props.runningWatts * Props.idlePowerFactor);
        }

                private float CaptureRoom(float share)
        {
            float byInert = share < 1f ? (CapacityM3 - inertM3) / (1f - share) : float.MaxValue;
            float byOxygen = share > 0f ? (CapacityM3 - oxygenM3) / share : float.MaxValue;
            return Mathf.Max(0f, Mathf.Min(byInert, byOxygen));
        }

                private void PumpOut(Map map, IntVec3 cell, float capturedM3, float kPa, float share)
        {
            float cellVolumes = capturedM3 * GasTankMath.StandardKPa / Mathf.Max(0.01f, kPa) / GasTankMath.CellColumnMetres;
            float vapor;
            if (!AtmosphereInterface.TryGetAbsoluteVapor(map, cell, out vapor) || vapor < 0f) vapor = 0f;
            float vaporShare = Mathf.Clamp01(vapor * 100f / Mathf.Max(1000f, kPa * 1000f));
            AtmosphereInterface.AddVolumeSource(map, cell, -cellVolumes * (1f - vaporShare), share * 100f, 0f);
            if (vapor > 0f)
            {
                float removed = vapor * Mathf.Min(1f, cellVolumes);
                AtmosphereInterface.AddMoistureDelta(map, cell, -removed);
                waterPoolKg += removed / WaterMath.HpaCellPerKg(FacilityMath.Celsius(map, cell, parent));
            }
            oxygenM3 = Mathf.Min(CapacityM3, oxygenM3 + capturedM3 * share);
            inertM3 = Mathf.Min(CapacityM3, inertM3 + capturedM3 * (1f - share));
        }

        public override string CompInspectStringExtra()
        {
            float unit = GasTankMath.UnitCubicMetres;
            string s = "AO_GasPumpStores".Translate((inertM3 / unit).ToString("0.#"), Props.storeUnits.ToString("0"),
                inertTarget.ToStringPercent("0"), (oxygenM3 / unit).ToString("0.#"), oxygenTarget.ToStringPercent("0"));
            s += "\n" + "AO_GasPumpGoals".Translate(GasTankMath.Hpa(goalKPa), goalOxygen.ToString("0"),
                lastKPa >= 0f ? GasTankMath.Hpa(lastKPa) : "?", lastOxygen.ToString("0"), Props.unitsPerHour.ToString("0.#"));
            if (status != null) s += "\n" + status;
            return s;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            foreach (Gizmo g in GoalStepGizmos.Pressure(parent, () => goalKPa, v => goalKPa = v, "AO_GasPumpPressureGoalTip"))
                yield return g;
            foreach (Gizmo g in GoalStepGizmos.Oxygen(parent, () => goalOxygen, v => goalOxygen = v, "AO_GasPumpOxygenGoalTip"))
                yield return g;
            yield return new GasSliderGizmo("AO_GasPumpInertTargetTitle".Translate(), "AO_GasPumpTargetTip".Translate(),
                () => inertTarget, v => inertTarget = Mathf.Round(v * 20f) / 20f,
                () => "AO_GasPumpTargetBar".Translate(inertTarget.ToStringPercent("0"), Fill(false).ToStringPercent("0")));
            yield return new GasSliderGizmo("AO_GasPumpOxygenTargetTitle".Translate(), "AO_GasPumpTargetTip".Translate(),
                () => oxygenTarget, v => oxygenTarget = Mathf.Round(v * 20f) / 20f,
                () => "AO_GasPumpTargetBar".Translate(oxygenTarget.ToStringPercent("0"), Fill(true).ToStringPercent("0")));
            yield return new Command_Toggle
            {
                defaultLabel = "AO_GasPumpAutoRefill".Translate(),
                defaultDesc = "AO_GasPumpAutoRefillDesc".Translate(),
                icon = TexCommand.ForbidOff,
                isActive = () => autoHaul,
                toggleAction = () => { autoHaul = !autoHaul; }
            };
        }
    }

        public class WorkGiver_GasPumpHauling : WorkGiver_Scanner
    {
        private static List<ThingDef> pumpDefs;
        private static readonly List<Thing> found = new List<Thing>();

        public override PathEndMode PathEndMode => PathEndMode.Touch;

        private static List<ThingDef> PumpDefs()
        {
            if (pumpDefs != null) return pumpDefs;
            pumpDefs = new List<ThingDef>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
                if (def.HasComp(typeof(CompGasPump))) pumpDefs.Add(def);
            return pumpDefs;
        }

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            List<ThingDef> defs = PumpDefs();
            for (int i = 0; i < defs.Count; i++)
                if (pawn.Map.listerBuildings.ColonistsHaveBuilding(defs[i])) return false;
            return true;
        }

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            found.Clear();
            List<ThingDef> defs = PumpDefs();
            for (int i = 0; i < defs.Count; i++)
                foreach (Building b in pawn.Map.listerBuildings.AllBuildingsColonistOfDef(defs[i])) found.Add(b);
            return found;
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false) => JobOnThing(pawn, t, forced) != null;

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompGasPump pump = t.TryGetComp<CompGasPump>();
            if (pump == null || t.Faction != pawn.Faction || t.IsForbidden(pawn) || !pawn.CanReserve(t, 1, -1, null, forced)) return null;
            for (int k = 0; k < 2; k++)
                if (pump.WantsEmpty(k == 0, forced))
                    return JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_EmptyGasPump"), t);
            for (int k = 0; k < 2; k++)
            {
                bool oxygenStore = k == 0;
                if (!pump.WantsRefill(oxygenStore, forced)) continue;
                Thing tank = GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForGroup(ThingRequestGroup.HaulableEver),
                    PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f, th =>
                    {
                        CompGasTank gas = th.TryGetComp<CompGasTank>();
                        return gas != null && th.def.category == ThingCategory.Item
                            && (gas.oxygenPercent >= CompGasPump.OxygenTankThreshold) == oxygenStore
                            && pump.UnitsThatFit(gas.oxygenPercent) >= 1
                            && !th.IsForbidden(pawn) && pawn.CanReserve(th, 10, 1, null, forced);
                    });
                if (tank == null) continue;
                CompGasTank tankGas = tank.TryGetComp<CompGasTank>();
                int count = Mathf.Min(pump.UnitsThatFit(tankGas.oxygenPercent), tank.stackCount, pawn.carryTracker.MaxStackSpaceEver(tank.def));
                if (count < 1) continue;
                Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_RefillGasPump"), tank, t);
                job.count = count;
                return job;
            }
            return null;
        }
    }

    public class JobDriver_RefillGasPump : JobDriver
    {
        private const int RefillTicks = 120;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 10, job.count, null, errorOnFailed) && pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            yield return Toils_General.Wait(RefillTicks, TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B);
            Toil fill = ToilMaker.MakeToil("AO_RefillGasPump");
            fill.defaultCompleteMode = ToilCompleteMode.Instant;
            fill.initAction = () =>
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                CompGasPump pump = job.targetB.Thing != null ? job.targetB.Thing.TryGetComp<CompGasPump>() : null;
                if (carried == null || pump == null) return;
                int used = pump.Deposit(carried);
                if (used >= carried.stackCount) carried.Destroy();
                else if (used > 0) carried.SplitOff(used).Destroy();
                if (pawn.carryTracker.CarriedThing != null
                    && pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing dropped) && dropped != null)
                {
                    Job haul = HaulAIUtility.HaulToStorageJob(pawn, dropped, false);
                    if (haul != null) pawn.jobs.jobQueue.EnqueueFirst(haul, JobTag.Misc);
                }
            };
            yield return fill;
        }
    }

        public class JobDriver_EmptyGasPump : JobDriver
    {
        private const int EmptyTicks = 120;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOnIncapable(PawnCapacityDefOf.Manipulation);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(EmptyTicks, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A);
            Toil take = ToilMaker.MakeToil("AO_EmptyGasPump");
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            take.initAction = () =>
            {
                CompGasPump pump = job.targetA.Thing != null ? job.targetA.Thing.TryGetComp<CompGasPump>() : null;
                if (pump == null) return;
                for (int k = 0; k < 2; k++)
                {
                    bool oxygen = k == 0;
                    if (!pump.WantsEmpty(oxygen, true)) continue;
                    Thing tanks = pump.Withdraw(oxygen, pump.UnitsAboveTarget(oxygen));
                    if (tanks == null) continue;
                    if (!GenPlace.TryPlaceThing(tanks, pawn.Position, pawn.Map, ThingPlaceMode.Near, out Thing placed) || placed == null) return;
                    Job haul = HaulAIUtility.HaulToStorageJob(pawn, placed, false);
                    if (haul != null) pawn.jobs.jobQueue.EnqueueFirst(haul, JobTag.Misc);
                    return;
                }
            };
            yield return take;
        }
    }
}
