using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Patches;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.RimWorld
{
        internal sealed class WindTransport
    {
        public const float Gravity = 9.81f;
                public const float ToleranceFactor = 1.5f;
                public const float PawnToleranceFactor = 1f;
        public const float StandardDensity = 1.225f;
        private const float StandardAirKelvin = 288.15f;
        private const float TicksPerGameHour = 2500f;
        public const float TickSeconds = 1f / 60f;
        private const int MaxElapsedTicks = 2500;
        private const int QuietTicksBeforeMessage = 2500;
        private const float CorpseReferenceSigma = 60f / 0.7f;
                private static float ItemSpeedFactor { get { return 1f / Mathf.Sqrt(Mathf.Max(0.01f, AtmosphereOverhaulSettings.WindCarriesScale)); } }
        private static float PawnThrowSpeedFactor { get { return 1f / Mathf.Sqrt(Mathf.Max(0.01f, AtmosphereOverhaulSettings.WindThrowsScale)); } }
        private const float LightestStandardSpeed = 9f;
        public const int ReboundTicks = 6;

        public enum Outcome : byte { Land, Wall, Rock, Cover, Pawn, Edge, Exit, Loss, Ingested }

                public sealed class Plan
        {
            public readonly List<Vector3> Points = new List<Vector3>(80);
            public Outcome Result;
            public IntVec3 RestCell;
            public IntVec3 TargetCell;
            public float ImpactSpeed;
            public float Apex;
            public float ExitHeading;
            public float Excess;

            public void Clear()
            {
                Points.Clear();
                Result = Outcome.Land;
                RestCell = IntVec3.Invalid;
                TargetCell = IntVec3.Invalid;
                ImpactSpeed = 0f;
                Apex = 0f;
                ExitHeading = 0f;
                Excess = 0f;
            }
        }

        private static readonly Dictionary<int, float> SigmaPerUnitCache = new Dictionary<int, float>();
        private static readonly Plan ScratchPlan = new Plan();
        private static ThingDef flyerDef;
        private static bool flyerDefResolved;

        private int lastCheckTick = -1;
        private int lastLaunchTick = -1000000;

        public int LaunchesTotal { get; private set; }
        public int LastCandidates { get; private set; }
        public int LastLaunches { get; private set; }
        public int LastEvaluated { get; private set; }

        internal static ThingDef FlyerDef
        {
            get
            {
                if (!flyerDefResolved)
                {
                    flyerDef = DefDatabase<ThingDef>.GetNamedSilentFail("AO_WindBorneThing");
                    flyerDefResolved = true;
                    if (flyerDef == null) Log.Error("[AtmosphereOverhaul] ThingDef AO_WindBorneThing is missing; wind transport is disabled.");
                }
                return flyerDef;
            }
        }

        public void Tick(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            WindLoadField field, LocalAtmosphereSettings s, int currentTick)
        {
            if (s.WindTransportEnabled <= 0f || engine == null || FlyerDef == null) return;
            int interval = Mathf.Max(1, s.WindDamageCheckIntervalTicks);
            if (lastCheckTick >= 0 && currentTick - lastCheckTick < interval) return;
            int elapsed = lastCheckTick >= 0 ? currentTick - lastCheckTick : interval;
            lastCheckTick = currentTick;
            if (elapsed <= 0) return;
            if (elapsed > MaxElapsedTicks) elapsed = MaxElapsedTicks;
            float hours = elapsed / TicksPerGameHour;
            LastCandidates = 0;
            LastLaunches = 0;
            LastEvaluated = 0;

            field.EnsureBuilt(engine, patches, currentTick);
            float pressureRatio = SurfacePressureRatio(map);
            float gust = Mathf.Max(0f, s.WindTransportGustFactor);
            float gustLoad = Mathf.Max(1.01f, s.WindDamageGustLoad);

            float densityMaxRatio = Mathf.Min(2f, AtmosphereMapComponent.MaxPressureRatio(map) * StandardAirKelvin / 150f);
            float gateScale = gust * gust * densityMaxRatio;
            float gripScale = Mathf.Sqrt(VacuumEnvironment.Grip(map));
            float lightest = LightestStandardSpeed * gripScale * Mathf.Min(1f, ItemSpeedFactor);
            if (field.MapMaxSq * gateScale < lightest * lightest) return;

            int launchBudget = Mathf.Max(0, Mathf.RoundToInt(s.WindTransportMaxLaunchesPerCheck));
            int flyerRoom = Mathf.Max(0, Mathf.RoundToInt(s.WindTransportMaxFlyers)) - map.listerThings.ThingsOfDef(FlyerDef).Count;
            if (launchBudget <= 0 || flyerRoom <= 0) return;

            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            float[] obstacle = engine.ObstacleMask;
            if (vx == null || vz == null || obstacle == null) return;
            int width = engine.Width;
            int height = engine.Height;
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float rate0 = Mathf.Max(0f, s.WindTransportRatePerHour);
            float rateCap = Mathf.Max(0f, s.WindTransportRateCap);
            int seed = map.uniqueID;

            TickPawns(map, engine, patches, field, s, currentTick, hours, gateScale, pressureRatio, vacuumMap);

            List<Thing> haulables = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);

            List<Thing> launch = TmpLaunch;
            launch.Clear();

            int haulableCount = AtmosphereOverhaulSettings.WindCarriesItems ? haulables.Count : 0;
            for (int i = 0; i < haulableCount; i++)
            {
                Thing thing = haulables[i];
                if (thing == null || !thing.Spawned || thing.def.category != ThingCategory.Item) continue;
                IntVec3 c = thing.Position;
                if (c.x < 0 || c.z < 0 || c.x >= width || c.z >= height) continue;

                float bound = field.BoundAt(WindLoadField.BlockIndex(c.x, c.z, width)) * gateScale;
                if (bound < lightest * lightest) continue;
                LastCandidates++;
                float sigma1 = SigmaPerUnit(thing, s, out bool corpse);
                if (sigma1 <= 0f) continue;
                float storage = StorageFactor(thing, map, s);

                float uc1Std = UnitThreshold(sigma1, StandardDensity, corpse, s) * storage * gripScale;
                if (bound < uc1Std * uc1Std) continue;

                int index = c.z * width + c.x;
                Vector2 wind = SampleWind(index, vx, vz, patches) * gust;
                float speed = wind.magnitude;
                if (speed < 0.1f) continue;
                float rho = StandardDensity * LocalDensityRatio(map, engine, index, pressureRatio, vacuumMap);
                if (rho < 0.005f) continue;
                LastEvaluated++;
                float uc1 = UnitThreshold(sigma1, rho, corpse, s) * storage * gripScale;
                if (speed <= uc1) continue;

                float ratio = speed / uc1;
                float hazard = Mathf.Min(rateCap, rate0 * (ratio * ratio - 1f));
                float roll = WindStructuralLoad.Hash01(seed, thing.thingIDNumber, currentTick, 0x2545F491u);
                if (ratio * ratio < gustLoad && roll >= 1f - Mathf.Exp(-hazard * hours)) continue;
                launch.Add(thing);
            }

            int launches = 0;
            for (int i = 0; i < launch.Count && launches < launchBudget && launches < flyerRoom; i++)
            {
                Thing thing = launch[i];
                if (thing == null || !thing.Spawned) continue;
                if (SafeLaunch(map, engine, patches, thing, s, currentTick, pressureRatio, vacuumMap, out WindBorneThing flyer))
                {
                    launches++;
                    Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_DangerousWind, map);
                    if (currentTick - lastLaunchTick >= QuietTicksBeforeMessage)
                        Messages.Message("AO_WindTransport_Started".Translate(), new LookTargets(flyer), MessageTypeDefOf.NegativeEvent, false);
                    lastLaunchTick = currentTick;
                }
            }
            launch.Clear();
            LastLaunches = launches;
            LaunchesTotal += launches;

            ThrowCollectedPawns(map, engine, patches, s, currentTick, pressureRatio, vacuumMap, Mathf.Max(0, flyerRoom - launches));
        }

        private static readonly List<Thing> TmpLaunch = new List<Thing>(64);
        private static readonly List<Pawn> TmpThrow = new List<Pawn>(8);

        internal struct PawnMass
        {
            public float Mass;
            public float Sigma;
            public int Tick;
        }

        private const int PawnMassRefreshTicks = 600;
        private const float PawnFrontalArea = 0.7f;
        private readonly Dictionary<int, PawnMass> pawnMass = new Dictionary<int, PawnMass>();

        public int LastStaggers { get; private set; }
        public int LastKnockdowns { get; private set; }
        public int LastThrows { get; private set; }
        public int ThrowsTotal { get; private set; }

        private static JobDef knockedDownJob;
        private static bool knockedDownJobResolved;

        internal static JobDef KnockedDownJob
        {
            get
            {
                if (!knockedDownJobResolved)
                {
                    knockedDownJob = DefDatabase<JobDef>.GetNamedSilentFail("AO_WindKnockedDown");
                    knockedDownJobResolved = true;
                }
                return knockedDownJob;
            }
        }

                internal PawnMass MassOf(Pawn pawn, int tick)
        {
            if (pawnMass.TryGetValue(pawn.thingIDNumber, out PawnMass cached) && tick - cached.Tick < PawnMassRefreshTicks)
                return cached;
            if (pawnMass.Count > 4096) pawnMass.Clear();
            float mass = Mathf.Max(0.1f, pawn.GetStatValue(StatDefOf.Mass));
            PawnMass entry = new PawnMass
            {
                Mass = mass,
                Sigma = mass / (PawnFrontalArea * Mathf.Pow(Mathf.Max(0.05f, pawn.BodySize), 2f / 3f)),
                Tick = tick
            };
            pawnMass[pawn.thingIDNumber] = entry;
            return entry;
        }

                private static float PawnScale(float sigma, float rho)
        {
            return Mathf.Sqrt(sigma / CorpseReferenceSigma) * Mathf.Sqrt(StandardDensity / Mathf.Max(0.005f, rho));
        }

        internal static bool IsLying(Pawn pawn)
        {
            return pawn.Downed || pawn.GetPosture() != PawnPosture.Standing;
        }

                internal static Pawn StandingPawnAt(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map)) return null;
            List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
            for (int i = 0; i < things.Count; i++)
                if (things[i] is Pawn p && !p.Dead && !IsLying(p) && !Airborne.Contains(p.thingIDNumber)) return p;
            return null;
        }

                private static readonly HashSet<int> Airborne = new HashSet<int>();

        private void TickPawns(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, WindLoadField field,
            LocalAtmosphereSettings s, int tick, float hours, float gateScale, float pressureRatio, bool vacuumMap)
        {
            LastStaggers = 0;
            LastKnockdowns = 0;
            LastThrows = 0;
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            int width = engine.Width, height = engine.Height;
            float gust = Mathf.Max(0f, s.WindTransportGustFactor);
            float gustLoad = Mathf.Max(1.01f, s.WindDamageGustLoad);
            float rate0 = Mathf.Max(0f, s.WindTransportRatePerHour);
            float rateCap = Mathf.Max(0f, s.WindTransportRateCap);
            float staggerSpeed = Mathf.Max(1f, s.WindTransportPawnStaggerSpeed) * PawnToleranceFactor;
            float knockSpeed = Mathf.Max(1f, s.WindTransportPawnKnockdownSpeed);
            float throwSpeed = Mathf.Max(1f, s.WindTransportPawnThrowSpeed) * PawnToleranceFactor * PawnThrowSpeedFactor;
            float lyingFactor = Mathf.Max(1f, s.WindTransportLyingFactor);
            int seed = map.uniqueID;
            float gripScale = Mathf.Sqrt(VacuumEnvironment.Grip(map));
            float lightest = LightestStandardSpeed * gripScale * Mathf.Min(1f, PawnThrowSpeedFactor);
            List<Pawn> throwList = TmpThrow;
            throwList.Clear();
            Airborne.Clear();
            bool throwsOn = AtmosphereOverhaulSettings.WindThrowsPawns;

            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || !pawn.Spawned || pawn.Dead) continue;
                IntVec3 c = pawn.Position;
                if (c.x < 0 || c.z < 0 || c.x >= width || c.z >= height) continue;
                float bound = field.BoundAt(WindLoadField.BlockIndex(c.x, c.z, width)) * gateScale;
                if (bound < lightest * lightest) continue;
                if (AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, c)) continue;
                PawnMass m = MassOf(pawn, tick);
                bool flying = pawn.Flying;
                bool lying = !flying && IsLying(pawn);

                float floorStd = (lying ? throwSpeed * lyingFactor : flying ? throwSpeed : staggerSpeed) * PawnScale(m.Sigma, StandardDensity) * gripScale;
                if (bound < floorStd * floorStd) continue;

                int index = c.z * width + c.x;
                float speed = SampleWind(index, vx, vz, patches).magnitude * gust;
                float rho = StandardDensity * LocalDensityRatio(map, engine, index, pressureRatio, vacuumMap);
                if (rho < 0.005f || speed < 0.1f) continue;
                float scale = PawnScale(m.Sigma, rho) * gripScale;

                float uThrow = throwSpeed * scale * (lying ? lyingFactor : 1f);
                if (throwsOn && speed > uThrow && ((speed / uThrow) * (speed / uThrow) >= gustLoad
                    || Roll(seed, pawn, tick, 0x6C8E9CF5u, speed / uThrow, rate0, rateCap, hours)))
                {
                    throwList.Add(pawn);
                    Airborne.Add(pawn.thingIDNumber);
                    continue;
                }
                if (lying) continue;

                float uStagger = staggerSpeed * scale;
                if (!flying && speed > uStagger && !pawn.stances.stagger.Staggered
                    && Roll(seed, pawn, tick, 0x19E3779Bu, speed / uStagger, rate0, rateCap, hours))
                {
                    pawn.stances.StaggerFor(Mathf.Max(1, Mathf.RoundToInt(s.WindTransportStaggerTicks)));
                    LastStaggers++;
                    Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_DangerousWind, map);
                }
            }

        }

                private void ThrowCollectedPawns(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches,
            LocalAtmosphereSettings s, int tick, float pressureRatio, bool vacuumMap, int flyerRoom)
        {
            List<Pawn> throwList = TmpThrow;
            int budget = Mathf.Min(flyerRoom, Mathf.Max(0, Mathf.RoundToInt(s.WindTransportMaxThrowsPerCheck)));
            for (int i = 0; i < throwList.Count && LastThrows < budget; i++)
            {
                Pawn pawn = throwList[i];
                if (pawn == null || !pawn.Spawned) continue;
                if (SafeThrow(map, engine, patches, pawn, s, tick, pressureRatio, vacuumMap))
                    LastThrows++;
            }
            throwList.Clear();
            Airborne.Clear();
            ThrowsTotal += LastThrows;
        }

                internal float WalkFactor(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, Pawn pawn,
            IntVec3 from, IntVec3 to, LocalAtmosphereSettings s)
        {
            if (s.WindWalkEnabled <= 0f || engine == null) return 1f;
            int width = engine.Width;
            if (to.x < 0 || to.z < 0 || to.x >= width || to.z >= engine.Height) return 1f;
            int index = to.z * width + to.x;
            Vector2 wind = SampleWind(index, engine.VelocityXSnapshot, engine.VelocityZSnapshot, patches);
            float calm = Mathf.Max(0f, s.WindWalkCalmSpeed);
            if (wind.sqrMagnitude < calm * calm) return 1f;
            Vector2 d = new Vector2(to.x - from.x, to.z - from.z);
            if (d.sqrMagnitude < 0.5f) return 1f;
            d.Normalize();
            float along = wind.x * d.x + wind.y * d.y;
            float across = Mathf.Abs(wind.x * d.y - wind.y * d.x);
            PawnMass m = MassOf(pawn, Find.TickManager != null ? Find.TickManager.TicksGame : 0);
            float crossLoss = Mathf.Max(0f, s.WindWalkCrosswindLoss);

            if (pawn.Flying)
            {
                float airspeed = Mathf.Max(0.5f, s.WindWalkFlyerAirspeed) * Mathf.Sqrt(m.Sigma / CorpseReferenceSigma);
                float fa = 1f + along / airspeed;
                float r = across / airspeed;
                float fc = 1f - crossLoss * Mathf.Min(r * r, 1f);
                return Mathf.Clamp(fa * fc, Mathf.Max(0.01f, s.WindWalkFlyerMinFactor), Mathf.Max(1f, s.WindWalkFlyerMaxFactor));
            }

            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float rho = StandardDensity * LocalDensityRatio(map, engine, index, SurfacePressureRatio(map), vacuumMap);
            if (rho < 0.005f) return 1f;
            float uk = Mathf.Max(1f, s.WindTransportPawnKnockdownSpeed) * PawnScale(m.Sigma, rho)
                * (pawn.Downed || pawn.Crawling ? Mathf.Max(1f, s.WindTransportLyingFactor) : 1f);
            float qa = (along / uk) * (along / uk);
            float qc = (across / uk) * (across / uk);
            float f = along < 0f
                ? 1f - Mathf.Max(0f, s.WindWalkHeadwindLoss) * qa
                : 1f + Mathf.Max(0f, s.WindWalkTailwindGain) * Mathf.Min(qa, 1f);
            f *= 1f - crossLoss * Mathf.Min(qc, 1f);
            return Mathf.Clamp(f, Mathf.Max(0.01f, s.WindWalkMinFactor), Mathf.Max(1f, s.WindWalkMaxFactor));
        }

        private static bool Roll(int seed, Pawn pawn, int tick, uint salt, float ratio, float rate0, float rateCap, float hours)
        {
            float hazard = Mathf.Min(rateCap, rate0 * (ratio * ratio - 1f));
            return WindStructuralLoad.Hash01(seed, pawn.thingIDNumber, tick, salt) < 1f - Mathf.Exp(-hazard * hours);
        }

                internal static void Knockdown(Pawn pawn, float excess, int stunTicks, LocalAtmosphereSettings s)
        {
            if (pawn == null || pawn.Dead || !pawn.Spawned) return;
            if (pawn.carryTracker != null && pawn.carryTracker.CarriedThing != null)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing _);
            if (stunTicks > 0 && pawn.stances != null && pawn.stances.stunner != null)
                pawn.stances.stunner.StunFor(stunTicks, null, false, true);
            JobDef def = KnockedDownJob;
            if (pawn.Downed || pawn.jobs == null || def == null) return;
            if (pawn.CurJobDef == def) return;
            Job job = JobMaker.MakeJob(def);
            job.count = Mathf.Max(1, Mathf.RoundToInt(Mathf.Lerp(Mathf.Max(0f, s.WindTransportLieMinTicks),
                Mathf.Max(0f, s.WindTransportLieMaxTicks), Mathf.Clamp01(excess))));
            pawn.jobs.StartJob(job, JobCondition.InterruptForced, null, false, true);
        }

        private bool SafeThrow(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, Pawn pawn,
            LocalAtmosphereSettings s, int tick, float pressureRatio, bool vacuumMap)
        {
            IntVec3 at = pawn.Position;
            try { return TryThrowPawn(map, engine, patches, pawn, s, tick, pressureRatio, vacuumMap, Vector2.zero, out WindBorneThing _); }
            catch (System.Exception) { PutBack(pawn, at, map); return false; }
        }

        private bool SafeLaunch(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, Thing thing,
            LocalAtmosphereSettings s, int tick, float pressureRatio, bool vacuumMap, out WindBorneThing flyer)
        {
            IntVec3 at = thing.Position;
            flyer = null;
            try { return TryLaunch(map, engine, patches, thing, s, tick, pressureRatio, vacuumMap, Vector2.zero, out flyer); }
            catch (System.Exception) { PutBack(thing, at, map); flyer = null; return false; }
        }

        private static void PutBack(Thing thing, IntVec3 at, Map map)
        {
            try
            {
                if (thing == null || thing.Destroyed || thing.Spawned || thing.ParentHolder is WindBorneThing) return;
                if (thing.holdingOwner != null) thing.holdingOwner.Remove(thing);
                if (at.IsValid && at.InBounds(map)) GenPlace.TryPlaceThing(thing, at, map, ThingPlaceMode.Near);
            }
            catch (System.Exception) { }
        }

        internal bool TryThrowPawn(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, Pawn pawn,
            LocalAtmosphereSettings s, int tick, float pressureRatio, bool vacuumMap, Vector2 forcedWind, out WindBorneThing flyer)
        {
            flyer = null;
            if (pressureRatio < 0f) pressureRatio = SurfacePressureRatio(map);
            IntVec3 origin = pawn.Position;
            int index = origin.z * engine.Width + origin.x;
            float gust = Mathf.Max(0f, s.WindTransportGustFactor);
            Vector2 wind = forcedWind != Vector2.zero ? forcedWind
                : SampleWind(index, engine.VelocityXSnapshot, engine.VelocityZSnapshot, patches) * gust;
            float speed = wind.magnitude;
            float rho = StandardDensity * LocalDensityRatio(map, engine, index, pressureRatio, vacuumMap);
            if (speed < 0.1f || rho < 0.005f) return false;
            PawnMass m = MassOf(pawn, tick);
            float grip = VacuumEnvironment.Grip(map);
            float uThrow = Mathf.Max(1f, s.WindTransportPawnThrowSpeed) * PawnToleranceFactor * PawnThrowSpeedFactor * PawnScale(m.Sigma, rho) * Mathf.Sqrt(grip)
                * (IsLying(pawn) ? Mathf.Max(1f, s.WindTransportLyingFactor) : 1f);
            if (speed <= uThrow) return false;
            float excess = 1f - (uThrow / speed) * (uThrow / speed);
            float dragLength = 2f * m.Sigma / (rho * Mathf.Max(0.01f, s.WindTransportDragCoefficient));
            bool exitAllowed = AtmosphereOverhaulMod.Settings != null && AtmosphereOverhaulMod.Settings.localWindCarriesOffMap;
            Plan plan = ScratchPlan;
            if (!PlanFlight(map, engine, patches, origin, excess, dragLength, s.WindTransportPawnMaxDistance / Mathf.Sqrt(grip), s, exitAllowed, forcedWind,
                pawn.thingIDNumber ^ (tick * 31), plan, grip))
                return false;

            float fireSize = 0f;
            if (pawn.GetAttachment(ThingDefOf.Fire) is Fire fire) fireSize = fire.fireSize;
            if (pawn.carryTracker != null && pawn.carryTracker.CarriedThing != null)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing _);
            bool drafted = pawn.Drafted;
            bool selected = Find.Selector != null && Find.Selector.IsSelected(pawn);
            if (pawn.jobs != null) pawn.jobs.StopAll();
            if (pawn.pather != null) pawn.pather.StopDead();
            pawn.DeSpawn(DestroyMode.WillReplace);
            flyer = (WindBorneThing)ThingMaker.MakeThing(FlyerDef);
            flyer.Setup(pawn, plan, m.Mass, Mathf.Max(0f, s.WindTransportSpinDegPerSec), fireSize, map.uniqueID ^ pawn.thingIDNumber);
            flyer.SetPawnState(drafted, selected);
            GenSpawn.Spawn(flyer, origin, map);

            if (Find.GameEnder != null) Find.GameEnder.CheckOrUpdateGameOver();
            if (pawn.IsColonist)
                Messages.Message("AO_WindTransport_PawnBlown".Translate(pawn.LabelShortCap), new LookTargets(flyer), MessageTypeDefOf.NegativeEvent, false);
            return true;
        }

                internal bool TryLaunch(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, Thing thing,
            LocalAtmosphereSettings s, int tick, float pressureRatio, bool vacuumMap, Vector2 forcedWind, out WindBorneThing flyer)
        {
            flyer = null;
            if (pressureRatio < 0f) pressureRatio = SurfacePressureRatio(map);
            int width = engine.Width;
            IntVec3 origin = thing.Position;
            if (AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, origin)) return false;
            int index = origin.z * width + origin.x;
            float gust = Mathf.Max(0f, s.WindTransportGustFactor);
            Vector2 wind = forcedWind != Vector2.zero ? forcedWind
                : SampleWind(index, engine.VelocityXSnapshot, engine.VelocityZSnapshot, patches) * gust;
            float speed = wind.magnitude;
            float rho = StandardDensity * LocalDensityRatio(map, engine, index, pressureRatio, vacuumMap);
            if (speed < 0.1f || rho < 0.005f) return false;
            float sigma1 = SigmaPerUnit(thing, s, out bool corpse);
            if (sigma1 <= 0f) return false;
            float storage = StorageFactor(thing, map, s);
            float grip = VacuumEnvironment.Grip(map);
            float uc1 = UnitThreshold(sigma1, rho, corpse, s) * storage * Mathf.Sqrt(grip);
            if (speed <= uc1) return false;

            int count = thing.stackCount;
            int parcel = 1;
            if (count > 1 && !corpse)
            {
                double maxParcel = Math.Pow(speed / uc1, 6.0);
                float r = WindStructuralLoad.Hash01(map.uniqueID, thing.thingIDNumber, tick, 0x68E31DA4u);
                parcel = Mathf.Clamp((int)Math.Round(Math.Min(count, maxParcel) * (0.15 + 0.85 * r * r)), 1, count);
            }
            float sigma = corpse ? sigma1 : sigma1 * Mathf.Pow(parcel, 1f / 3f);
            float uc = corpse ? uc1 : uc1 * Mathf.Pow(parcel, 1f / 6f);
            if (uc >= speed) uc = speed * 0.999f;
            float mass = UnitMass(thing) * (corpse ? 1 : parcel);
            float excess = 1f - (uc / speed) * (uc / speed);
            float dragLength = 2f * sigma / (rho * Mathf.Max(0.01f, s.WindTransportDragCoefficient));

            bool exitAllowed = AtmosphereOverhaulMod.Settings != null && AtmosphereOverhaulMod.Settings.localWindCarriesOffMap;
            Plan plan = ScratchPlan;
            int planSeed = thing.thingIDNumber ^ (tick * 31);
            if (!PlanFlight(map, engine, patches, origin, excess, dragLength, s.WindTransportMaxDistance / Mathf.Sqrt(grip), s, exitAllowed, forcedWind, planSeed, plan, grip))
                return false;

            float fireSize = 0f;
            if (thing.IsBurning())
            {
                Fire fire = map.thingGrid.ThingAt<Fire>(origin);
                fireSize = fire != null ? fire.fireSize : 0.5f;
            }

            Thing carried = thing.SplitOff(parcel);
            flyer = (WindBorneThing)ThingMaker.MakeThing(FlyerDef);
            flyer.Setup(carried, plan, mass, Mathf.Max(0f, s.WindTransportSpinDegPerSec), fireSize, map.uniqueID ^ thing.thingIDNumber);
            GenSpawn.Spawn(flyer, origin, map);
            return true;
        }

                internal static bool PlanFlight(Map map, LocalAtmosphereEngine engine, TemporalPatchManager patches, IntVec3 origin,
            float excess, float dragLength, float maxDistance, LocalAtmosphereSettings s, bool exitAllowed, Vector2 forcedWind, int seed, Plan plan,
            float grip = 1f)
        {

            grip = Mathf.Clamp(grip, 0.01f, 1f);
            float g = Gravity * grip;
            plan.Clear();
            plan.Excess = Mathf.Clamp01(excess);
            float[] vx = engine.VelocityXSnapshot;
            float[] vz = engine.VelocityZSnapshot;
            float[] obstacle = engine.ObstacleMask;
            int width = engine.Width, height = engine.Height;
            float gust = Mathf.Max(0f, s.WindTransportGustFactor);
            float flightTime = Mathf.Max(TickSeconds, Mathf.Max(0f, s.WindTransportFlightTimeMax) * Mathf.Clamp01(excess) / Mathf.Sqrt(grip));
            int ticks = Mathf.Max(1, Mathf.CeilToInt(flightTime / TickSeconds));
            float vz0 = g * flightTime * 0.5f;

            plan.Apex = grip * (g * flightTime * flightTime / 8f);
            maxDistance = Mathf.Max(1f, maxDistance);
            float coverPerFill = Mathf.Max(0f, s.WindTransportCoverHeightPerFill);
            float treeHeight = Mathf.Max(0f, s.WindTransportTreeHeight);
            float treeChance = Mathf.Clamp01(s.WindTransportTreeCatchChance);
            float coverChance = Mathf.Clamp01(s.WindTransportCoverCatchChance);
            float pawnChance = Mathf.Clamp01(s.WindTransportDebrisHitChance);

            AtmosphereMapComponent atmosphere = map.GetComponent<AtmosphereMapComponent>();
            Vector2 start = new Vector2(origin.x + 0.5f, origin.z + 0.5f);
            Vector2 pos = start;
            Vector2 vel = Vector2.zero;
            IntVec3 prev = origin;
            plan.Points.Add(new Vector3(pos.x, 0f, pos.y));
            bool ended = false;

            for (int k = 1; k <= ticks && !ended; k++)
            {
                int index = prev.z * width + prev.x;
                Vector2 wind = forcedWind != Vector2.zero ? forcedWind : SampleWind(index, vx, vz, patches) * gust;
                float speed = wind.magnitude;
                float tau = dragLength / Mathf.Max(1f, speed);
                vel += (wind - vel) * Mathf.Min(1f, TickSeconds / Mathf.Max(1e-4f, tau));
                pos += vel * TickSeconds;
                float t = k * TickSeconds;
                float h = Mathf.Max(0f, vz0 * t - 0.5f * g * t * t);
                IntVec3 cell = new IntVec3(Mathf.FloorToInt(pos.x), 0, Mathf.FloorToInt(pos.y));

                if (cell != prev)
                {
                    if (cell.x < 0 || cell.z < 0 || cell.x >= width || cell.z >= height)
                    {
                        if (exitAllowed)
                        {
                            plan.Result = Outcome.Exit;
                            plan.ExitHeading = HeadingOf(vel);
                            plan.Points.Add(new Vector3(pos.x, h, pos.y));
                        }
                        else
                        {
                            plan.Result = Outcome.Edge;
                        }
                        plan.RestCell = prev;
                        plan.ImpactSpeed = vel.magnitude;
                        break;
                    }

                    if (cell.x != prev.x && cell.z != prev.z)
                    {
                        int a = prev.z * width + cell.x, b = cell.z * width + prev.x;
                        if (obstacle[a] <= 0f && obstacle[b] <= 0f)
                        {
                            if (prev == origin) return false;
                            Impact(map, plan, new IntVec3(cell.x, 0, prev.z), prev, vel);
                            break;
                        }
                    }
                    int ci = cell.z * width + cell.x;
                    if (obstacle[ci] <= 0f)
                    {
                        if (prev == origin) return false;
                        Impact(map, plan, cell, prev, vel);
                        break;
                    }

                    if (atmosphere != null && atmosphere.RunningJetAtInlet(ci) != null)
                    {
                        plan.Result = Outcome.Ingested;
                        plan.TargetCell = cell;
                        plan.RestCell = cell;
                        plan.ImpactSpeed = vel.magnitude;
                        plan.Points.Add(new Vector3(pos.x, h, pos.y));
                        break;
                    }
                    Thing cover = map.coverGrid[cell];
                    if (cover != null && !(cover is Building_Door))
                    {
                        bool caught;

                        float chance = cover is Plant ? treeChance : coverChance;
                        float coverHeight = cover is Plant ? treeHeight : cover.def.fillPercent * coverPerFill;
                        caught = h < coverHeight && (chance >= 1f || WindStructuralLoad.Hash01(seed, ci, k, 0x1D872B41u) < chance);
                        if (caught)
                        {
                            if (prev == origin) return false;
                            plan.Result = Outcome.Cover;
                            plan.TargetCell = cell;
                            plan.RestCell = prev;
                            plan.ImpactSpeed = vel.magnitude;
                            AddRebound(plan, prev, vel, h);
                            break;
                        }
                    }
                    Pawn pawn = StandingPawnAt(map, cell);
                    if (pawn != null && h < 2f && WindStructuralLoad.Hash01(seed, ci, k, 0x7A3B9C2Du) < pawnChance)
                    {
                        plan.Result = Outcome.Pawn;
                        plan.TargetCell = cell;
                        plan.RestCell = cell;
                        plan.ImpactSpeed = vel.magnitude;
                        plan.Points.Add(new Vector3(pos.x, h, pos.y));
                        break;
                    }
                    prev = cell;
                }
                plan.Points.Add(new Vector3(pos.x, h, pos.y));
                if ((pos - start).sqrMagnitude >= maxDistance * maxDistance) ended = true;
            }

            if (plan.Result == Outcome.Land)
            {
                plan.RestCell = prev;
                plan.ImpactSpeed = vel.magnitude;
            }
            if (plan.Result == Outcome.Land || plan.Result == Outcome.Edge)
            {
                if (plan.RestCell == origin) return false;

                Vector3 last = plan.Points[plan.Points.Count - 1];
                plan.Points[plan.Points.Count - 1] = new Vector3(last.x, 0f, last.z);
                if (IsLossTerrain(plan.RestCell.GetTerrain(map))) plan.Result = Outcome.Loss;
            }
            return true;
        }

        private static void Impact(Map map, Plan plan, IntVec3 wallCell, IntVec3 restCell, Vector2 vel)
        {
            Building edifice = wallCell.GetEdifice(map);
            bool rock = edifice != null && edifice.def.building != null && edifice.def.building.isNaturalRock;
            plan.Result = rock ? Outcome.Rock : Outcome.Wall;
            plan.TargetCell = wallCell;
            plan.RestCell = restCell;
            plan.ImpactSpeed = vel.magnitude;
            Vector3 last = plan.Points[plan.Points.Count - 1];
            AddRebound(plan, restCell, vel, last.y);
        }

                private static void AddRebound(Plan plan, IntVec3 restCell, Vector2 vel, float height)
        {
            Vector3 from = plan.Points[plan.Points.Count - 1];
            Vector2 back = vel.sqrMagnitude > 1e-6f ? -vel.normalized : Vector2.zero;
            Vector2 rest = new Vector2(restCell.x + 0.5f, restCell.z + 0.5f);
            Vector2 target = rest + back * 0.3f;
            target.x = Mathf.Clamp(target.x, restCell.x + 0.05f, restCell.x + 0.95f);
            target.y = Mathf.Clamp(target.y, restCell.z + 0.05f, restCell.z + 0.95f);
            for (int i = 1; i <= ReboundTicks; i++)
            {
                float f = i / (float)ReboundTicks;
                float x = Mathf.Lerp(from.x, target.x, f);
                float z = Mathf.Lerp(from.z, target.y, f);
                float h = Mathf.Lerp(height, 0f, f) + 0.15f * Mathf.Sin(f * Mathf.PI);
                plan.Points.Add(new Vector3(x, Mathf.Max(0f, h), z));
            }
        }

        internal static bool IsLossTerrain(TerrainDef terrain)
        {
            if (terrain == null) return false;
            if (terrain.passability == Traversability.Impassable) return true;
            return TerrainDefOf.Space != null && terrain == TerrainDefOf.Space;
        }

        private static float HeadingOf(Vector2 v)
        {
            float deg = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
            return deg < 0f ? deg + 360f : deg;
        }

                internal static float SigmaPerUnit(Thing thing, LocalAtmosphereSettings s, out bool corpse)
        {
            corpse = false;
            if (thing is Corpse body)
            {
                Pawn inner = body.InnerPawn;
                if (inner == null) return 0f;
                corpse = true;
                float m = inner.GetStatValue(StatDefOf.Mass);
                float size = Mathf.Max(0.05f, inner.BodySize);
                return m / (0.7f * Mathf.Pow(size, 2f / 3f));
            }
            Thing massThing = thing is MinifiedThing minified && minified.InnerThing != null ? minified.InnerThing : thing;
            int key = (massThing.def.shortHash << 16) | (massThing.Stuff != null ? massThing.Stuff.shortHash : 0);
            if (thing is MinifiedThing) key ^= 0x5A5A0000;
            if (SigmaPerUnitCache.TryGetValue(key, out float sigma)) return sigma;
            float mass = massThing.GetStatValue(StatDefOf.Mass);
            float packing = PackingDensity(thing, s);
            sigma = mass > 0f ? Mathf.Pow(packing, 2f / 3f) * Mathf.Pow(mass, 1f / 3f) : 0f;
            SigmaPerUnitCache[key] = sigma;
            return sigma;
        }

                internal static void ClearCaches()
        {
            SigmaPerUnitCache.Clear();
        }

        private static float UnitMass(Thing thing)
        {
            if (thing is Corpse body) return body.InnerPawn != null ? body.InnerPawn.GetStatValue(StatDefOf.Mass) : 60f;
            if (thing is MinifiedThing minified && minified.InnerThing != null) return minified.InnerThing.GetStatValue(StatDefOf.Mass);
            return thing.GetStatValue(StatDefOf.Mass);
        }

                internal static float UnitThreshold(float sigma, float rho, bool corpse, LocalAtmosphereSettings s)
        {
            if (corpse)
            {
                return ItemSpeedFactor * ToleranceFactor * Mathf.Max(1f, s.WindTransportCorpseSpeed) * Mathf.Max(1f, s.WindTransportLyingFactor)
                    * Mathf.Sqrt(sigma / CorpseReferenceSigma) * Mathf.Sqrt(StandardDensity / Mathf.Max(0.005f, rho));
            }
            float mu = Mathf.Max(0f, s.WindTransportFriction);
            float cd = Mathf.Max(0.01f, s.WindTransportDragCoefficient);
            return ItemSpeedFactor * ToleranceFactor * Mathf.Sqrt(2f * mu * Gravity * sigma / (Mathf.Max(0.005f, rho) * cd));
        }

        private static float PackingDensity(Thing thing, LocalAtmosphereSettings s)
        {
            if (thing is MinifiedThing) return s.WindTransportDensityCrate;
            ThingDef def = thing.def;
            if (def == ThingDefOf.Silver || def == ThingDefOf.Gold) return s.WindTransportDensityPrecious;
            if (def.IsMetal) return s.WindTransportDensityMetal;
            if (In(def, ThingCategoryDefOf.Textiles) || In(def, ThingCategoryDefOf.Leathers) || In(def, ThingCategoryDefOf.Apparel))
                return s.WindTransportDensityTextile;
            if (In(def, ThingCategoryDefOf.StoneBlocks) || In(def, ThingCategoryDefOf.Chunks) || In(def, ThingCategoryDefOf.StoneChunks))
                return s.WindTransportDensityStone;
            if (In(def, ThingCategoryDefOf.Foods)) return s.WindTransportDensityFood;
            if (def == ThingDefOf.WoodLog || In(def, ThingCategoryDefOf.PlantMatter) || In(def, ThingCategoryDefOf.ResourcesRaw))
                return s.WindTransportDensityPlant;
            if (In(def, ThingCategoryDefOf.Manufactured)) return s.WindTransportDensityManufactured;
            return s.WindTransportDensityLight;
        }

        private static bool In(ThingDef def, ThingCategoryDef category)
        {
            return category != null && def.IsWithinCategory(category);
        }

                private static float StorageFactor(Thing thing, Map map, LocalAtmosphereSettings s)
        {
            Building edifice = thing.Position.GetEdifice(map);
            if (edifice == null) return 1f;
            if (edifice is Building_Storage || edifice is Building_WorkTable || edifice is IHaulDestination)
                return Mathf.Max(1f, s.WindTransportStorageFactor);
            return 1f;
        }

        internal static Vector2 SampleWind(int index, float[] vx, float[] vz, TemporalPatchManager patches)
        {
            if (vx == null || vz == null || (uint)index >= (uint)vx.Length) return Vector2.zero;
            float ux = vx[index], uz = vz[index];
            if (patches != null) patches.TryBlendVelocity(index, ref ux, ref uz);
            return new Vector2(ux, uz);
        }

        internal static float LocalDensityRatio(Map map, LocalAtmosphereEngine engine, int index, float pressureRatio, bool vacuumMap)
        {
            float kelvin = engine.TryGetTemperatureSnapshot(index, out float celsius) ? celsius + 273.15f : StandardAirKelvin;

            float airPressure = VacuumEnvironment.LocalPressureRatio(engine, index);
            return Mathf.Clamp(airPressure * StandardAirKelvin / Mathf.Max(150f, kelvin), 0f, 2f);
        }

        internal float SurfacePressureRatio(Map map)
        {

            return AtmosphereMapComponent.AmbientPressureRatio(map);
        }

                public bool TryGetReadout(Map map, LocalAtmosphereEngine engine, IntVec3 cell, LocalAtmosphereSettings s, out string line)
        {
            line = null;
            if (s.WindTransportEnabled <= 0f || engine == null) return false;
            Thing item = null;
            List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i].def.category == ThingCategory.Item && things[i].def.EverHaulable) { item = things[i]; break; }
            }
            if (item == null) return false;
            float sigma1 = SigmaPerUnit(item, s, out bool corpse);
            if (sigma1 <= 0f) return false;
            int index = map.cellIndices.CellToIndex(cell);
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            float rho = StandardDensity * LocalDensityRatio(map, engine, index, SurfacePressureRatio(map), vacuumMap);
            if (rho < 0.005f)
            {
                line = "AO_WindTransport_ReadoutVacuum".Translate(item.LabelShortCap);
                return true;
            }
            float storage = StorageFactor(item, map, s);
            float uc1 = UnitThreshold(sigma1, rho, corpse, s) * storage * Mathf.Sqrt(VacuumEnvironment.Grip(map));
            float ucAll = corpse ? uc1 : uc1 * Mathf.Pow(item.stackCount, 1f / 6f);
            float wind = SampleWind(index, engine.VelocityXSnapshot, engine.VelocityZSnapshot, null).magnitude * Mathf.Max(0f, s.WindTransportGustFactor);
            line = "AO_WindTransport_Readout".Translate(item.LabelShortCap, uc1.ToString("F0"), ucAll.ToString("F0"), wind.ToString("F0"));
            return true;
        }
    }
}
