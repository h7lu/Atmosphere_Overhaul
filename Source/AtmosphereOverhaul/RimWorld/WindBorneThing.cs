using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class WindBorneThing : ThingWithComps, IThingHolderWithDrawnPawn
    {
        private const float HeightDrawFactor = 0.6f;
        private const float MaxWallDamage = 40f;
        private const float MaxHitDamage = 15f;

        private static readonly Material ShadowMaterial =
            MaterialPool.MatFrom("Things/Skyfaller/SkyfallerShadowCircle", ShaderDatabase.Transparent);

        private ThingOwner<Thing> innerContainer;
        private List<Vector3> points = new List<Vector3>();
        private int age;
        private WindTransport.Outcome outcome;
        private IntVec3 restCell = IntVec3.Invalid;
        private IntVec3 targetCell = IntVec3.Invalid;
        private float impactSpeed;
        private float apex;
        private float exitHeading;
        private float mass;
        private float spinDegPerSec;
        private float startAngle;
        private float fireSize;
        private float excess;
        private bool pawnWasDrafted;
        private bool pawnWasSelected;
        private Graphic crateGraphic;

        public WindBorneThing()
        {
            innerContainer = new ThingOwner<Thing>(this);
        }

        public Thing Carried => innerContainer.Count > 0 ? innerContainer[0] : null;

        public float CurrentAngle => startAngle + spinDegPerSec * age * WindTransport.TickSeconds;

        public float HeldPawnDrawPos_Y => DrawPos.y;
        public float HeldPawnBodyAngle => CurrentAngle;
        public PawnPosture HeldPawnPosture => PawnPosture.LayingOnGroundNormal;

        public ThingOwner GetDirectlyHeldThings() => innerContainer;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        internal void Setup(Thing carried, WindTransport.Plan plan, float carriedMass, float spinRate, float burning, int hash)
        {

            innerContainer.dontTickContents = !(carried is Pawn);
            innerContainer.TryAdd(carried, false);
            points.Clear();
            points.AddRange(plan.Points);
            outcome = plan.Result;
            restCell = plan.RestCell;
            targetCell = plan.TargetCell;
            impactSpeed = plan.ImpactSpeed;
            apex = plan.Apex;
            exitHeading = plan.ExitHeading;
            mass = carriedMass;
            fireSize = burning;
            startAngle = 360f * WindStructuralLoad.Hash01(hash, 1, 0, 0x3F84D5B5u);
            spinDegPerSec = (hash & 1) == 0 ? spinRate : -spinRate;
            excess = plan.Excess;
            age = 0;
        }

        internal void SetPawnState(bool drafted, bool selected)
        {
            pawnWasDrafted = drafted;
            pawnWasSelected = selected;
        }

        public override Vector3 DrawPos
        {
            get
            {
                if (points.Count == 0) return base.DrawPos;
                Vector3 p = points[Mathf.Clamp(age, 0, points.Count - 1)];
                return new Vector3(p.x, def.Altitude, p.z + p.y * HeightDrawFactor);
            }
        }

        private Vector3 GroundPos
        {
            get
            {
                if (points.Count == 0) return base.DrawPos;
                Vector3 p = points[Mathf.Clamp(age, 0, points.Count - 1)];
                return new Vector3(p.x, def.Altitude, p.z);
            }
        }

        private float CurrentHeight => points.Count == 0 ? 0f : points[Mathf.Clamp(age, 0, points.Count - 1)].y;

        protected override void Tick()
        {
            try { FlightTick(); }
            catch (System.Exception) { EndQuietly(); }
        }

        private void EndQuietly()
        {
            try
            {
                Thing thing = Carried;
                Map map = Map;
                if (thing != null && !thing.Destroyed && map != null)
                {
                    innerContainer.Remove(thing);
                    IntVec3 cell = restCell.IsValid && restCell.InBounds(map) ? restCell : Position;
                    if (!GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near)) thing.Destroy(DestroyMode.Vanish);
                }
            }
            catch (System.Exception) { }
            try { if (!Destroyed) Destroy(); }
            catch (System.Exception) { }
        }

        private void FlightTick()
        {
            base.Tick();
            if (!Spawned) return;
            Thing cargo = Carried;
            if (cargo == null || cargo.Destroyed) { EndQuietly(); return; }
            age++;
            if (fireSize > 0f && age % 4 == 0)
            {
                FleckMaker.ThrowFireGlow(DrawPos, Map, 0.6f + fireSize * 0.3f);
                if (age % 12 == 0) FleckMaker.ThrowSmoke(DrawPos, Map, 0.5f + fireSize * 0.3f);
            }
            if (age >= points.Count - 1) Resolve();
        }

        private void Resolve()
        {
            Map map = Map;
            Thing thing = Carried;
            if (thing == null || map == null)
            {
                Destroy();
                return;
            }
            innerContainer.Remove(thing);
            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            LocalAtmosphereSettings s = component != null ? component.Settings : null;
            if (thing is Pawn pawn)
            {
                ResolvePawn(pawn, map, s ?? LocalAtmosphereSettings.Default);
                Destroy();
                return;
            }
            if (s == null)
            {
                PlaceOrVanish(thing, map, restCell.IsValid ? restCell : Position);
                Destroy();
                return;
            }

            float ke = 0.5f * mass * impactSpeed * impactSpeed;
            switch (outcome)
            {
                case WindTransport.Outcome.Exit:

                    if (VacuumEnvironment.IsVacuumMap(map)) thing.Destroy(DestroyMode.Vanish);
                    else WindLostThings.Add(map, thing, exitHeading);
                    Destroy();
                    return;
                case WindTransport.Outcome.Loss:
                    thing.Destroy(DestroyMode.Vanish);
                    FleckMaker.ThrowDustPuff(restCell.ToVector3Shifted(), map, 0.8f);
                    Destroy();
                    return;
                case WindTransport.Outcome.Wall:
                case WindTransport.Outcome.Rock:
                case WindTransport.Outcome.Cover:
                {
                    bool rock = outcome == WindTransport.Outcome.Rock;
                    Thing target = outcome == WindTransport.Outcome.Cover ? map.coverGrid[targetCell] : targetCell.GetEdifice(map);
                    if (!rock && target != null && !target.Destroyed && target.def.useHitPoints
                        && !(AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, targetCell)))
                    {
                        float wallDamage = Mathf.Min(MaxWallDamage, ke / Mathf.Max(1f, s.WindTransportWallJoulesPerHp));
                        if (wallDamage >= 1f) target.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Mathf.Floor(wallDamage)));
                    }
                    float itemDamage = ke / Mathf.Max(1f, s.WindTransportItemJoulesPerHp) * (rock ? Mathf.Max(1f, s.WindTransportRockFactor) : 1f);
                    DamageItem(thing, itemDamage, Mathf.Clamp01(s.WindTransportItemImpactMaxFraction));
                    PlayImpact(map, target, targetCell);
                    break;
                }
                case WindTransport.Outcome.Pawn:
                {
                    Pawn hit = WindTransport.StandingPawnAt(map, targetCell);
                    if (hit != null && !hit.Dead && !(AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, targetCell)))
                    {

                        float debris = Mathf.Min(Mathf.Max(0f, s.WindTransportDebrisMaxDamage), ke / Mathf.Max(1f, s.WindTransportDebrisJoulesPerHp));
                        ApplyBluntHits(hit, debris, LastDirection(), Prefs.DevMode ? "debris " + thing.LabelShort + DevFlight(ke) : null);
                        DamageItem(thing, ke / Mathf.Max(1f, s.WindTransportItemJoulesPerHp), Mathf.Clamp01(s.WindTransportItemImpactMaxFraction));
                        PlayImpact(map, hit, targetCell);
                    }
                    else
                    {
                        LandingDamage(thing, s);
                    }
                    break;
                }
                case WindTransport.Outcome.Ingested:
                {
                    AtmosphereOverhaul.Buildings.CompPairedJet jet = RunningJetAt(map, targetCell);
                    if (jet == null)
                    {
                        LandingDamage(thing, s);
                        break;
                    }

                    Thing hpThing = thing is MinifiedThing minified && minified.InnerThing != null ? minified.InnerThing : thing;
                    DamageItem(thing, hpThing.MaxHitPoints * Mathf.Clamp01(s.WindTransportJetIngestItemDamage), 1f);
                    float fraction = Mathf.Min(Mathf.Max(0f, s.WindTransportJetIngestJetDamageItemMax),
                        Mathf.Max(0f, s.WindTransportJetIngestJetDamageItemBase) + Mathf.Max(0f, s.WindTransportJetIngestJetDamagePerKg) * mass);
                    DamageJet(jet, fraction, 0.5f * Mathf.Clamp01(s.WindTransportJetIngestBreakdownChance), map);
                    break;
                }
                default:
                    LandingDamage(thing, s);
                    break;
            }

            if (!thing.Destroyed)
            {
                if (WindTransport.IsLossTerrain(restCell.GetTerrain(map))) thing.Destroy(DestroyMode.Vanish);
                else PlaceScattered(thing, map);
            }
            Destroy();
        }

                private void ResolvePawn(Pawn pawn, Map map, LocalAtmosphereSettings s)
        {
            if (outcome == WindTransport.Outcome.Exit)
            {
                WindLostThings.AddPawn(map, pawn, exitHeading, restCell, false, VacuumEnvironment.IsVacuumMap(map));
                return;
            }
            if (outcome == WindTransport.Outcome.Loss || WindTransport.IsLossTerrain(restCell.GetTerrain(map)))
            {
                TerrainDef terrain = restCell.GetTerrain(map);
                bool vacuum = TerrainDefOf.Space != null && terrain == TerrainDefOf.Space;
                WindLostThings.AddPawn(map, pawn, exitHeading, restCell, true, vacuum);
                return;
            }

            IntVec3 cell = restCell.IsValid && restCell.InBounds(map) ? restCell : Position;
            if (!cell.Standable(map)) cell = CellFinder.StandableCellNear(cell, map, 4f);
            if (!cell.IsValid) cell = Position;
            GenSpawn.Spawn(pawn, cell, map, WipeMode.VanishOrMoveAside);
            if (Find.GameEnder != null) Find.GameEnder.CheckOrUpdateGameOver();
            if (pawnWasDrafted && pawn.drafter != null && !pawn.Downed) pawn.drafter.Drafted = true;
            if (pawnWasSelected && Find.Selector != null) Find.Selector.Select(pawn, false, false);

            float joulesPerHp = Mathf.Max(1f, s.WindTransportPawnJoulesPerHp);
            float ke = 0.5f * mass * impactSpeed * impactSpeed;
            Vector3 direction = LastDirection();
            int stunMin, stunMax;
            float total;
            switch (outcome)
            {
                case WindTransport.Outcome.Wall:
                case WindTransport.Outcome.Rock:
                case WindTransport.Outcome.Cover:
                {
                    bool rock = outcome == WindTransport.Outcome.Rock;
                    Thing target = outcome == WindTransport.Outcome.Cover ? map.coverGrid[targetCell] : targetCell.GetEdifice(map);
                    if (!rock && target != null && !target.Destroyed && target.def.useHitPoints
                        && !(AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, targetCell)))
                    {
                        float wallDamage = Mathf.Min(MaxWallDamage, ke / Mathf.Max(1f, s.WindTransportWallJoulesPerHp));
                        if (wallDamage >= 1f) target.TakeDamage(new DamageInfo(DamageDefOf.Blunt, Mathf.Floor(wallDamage)));
                    }
                    PlayImpact(map, target, targetCell);
                    total = ke * (rock ? Mathf.Max(1f, s.WindTransportRockFactor) : 1f) / joulesPerHp;
                    stunMin = 180;
                    stunMax = 300;
                    break;
                }
                case WindTransport.Outcome.Pawn:
                {
                    Pawn other = WindTransport.StandingPawnAt(map, targetCell);
                    total = 0.5f * ke / joulesPerHp;
                    if (other != null && other != pawn && !other.Dead
                        && !(AtmosphereInterface.AnyShields && AtmosphereInterface.IsShielded(map, targetCell)))
                    {
                        ApplyBluntHits(other, Mathf.Max(1f, total), direction, Prefs.DevMode ? "hit by thrown " + pawn.LabelShort + DevFlight(ke) : null);
                        WindTransport.Knockdown(other, 0.5f, Rand.RangeInclusive(120, 240), s);
                    }
                    stunMin = 120;
                    stunMax = 240;
                    break;
                }
                case WindTransport.Outcome.Ingested:
                {
                    AtmosphereOverhaul.Buildings.CompPairedJet jet = RunningJetAt(map, targetCell);
                    if (jet != null)
                    {

                        float damage = Mathf.Max(0f, s.WindTransportJetIngestPawnDamage);
                        string cause = Prefs.DevMode ? "sucked into " + jet.parent.LabelShort : null;
                        ApplyHits(pawn, damage * 0.5f, direction, DamageDefOf.Cut, cause);
                        ApplyHits(pawn, damage * 0.5f, direction, DamageDefOf.Blunt, cause);
                        DamageJet(jet, Mathf.Max(0f, s.WindTransportJetIngestJetDamagePawn), Mathf.Clamp01(s.WindTransportJetIngestBreakdownChance), map);
                        if (pawn.IsColonist)
                            Messages.Message("AO_WindTransport_PawnIngested".Translate(pawn.LabelShortCap, jet.parent.LabelShort), pawn,
                                MessageTypeDefOf.NegativeHealthEvent, false);
                        if (fireSize > 0f && pawn.Spawned) pawn.TryAttachFire(fireSize, null);
                        WindTransport.Knockdown(pawn, 1f, Rand.RangeInclusive(180, 300), s);
                        return;
                    }
                    float landing = 0.5f * mass * (0.5f * impactSpeed * impactSpeed + 2f * WindTransport.Gravity * apex);
                    total = landing / joulesPerHp;
                    stunMin = 120;
                    stunMax = 240;
                    break;
                }
                default:
                {
                    float landing = 0.5f * mass * (0.5f * impactSpeed * impactSpeed + 2f * WindTransport.Gravity * apex);
                    total = landing / joulesPerHp;
                    stunMin = 120;
                    stunMax = 240;
                    break;
                }
            }
            ApplyBluntHits(pawn, Mathf.Max(1f, total), direction, Prefs.DevMode ? "thrown, " + outcome + DevFlight(total * joulesPerHp) : null);
            if (fireSize > 0f && pawn.Spawned) pawn.TryAttachFire(fireSize, null);
            WindTransport.Knockdown(pawn, excess, Rand.RangeInclusive(stunMin, stunMax), s);
        }

                private string DevFlight(float joules)
        {
            float distance = 0f;
            if (points.Count >= 2)
            {
                Vector3 a = points[0], b = points[points.Count - 1];
                distance = new Vector2(b.x - a.x, b.z - a.z).magnitude;
            }
            return " (flew " + distance.ToString("F1") + " cells in " + (points.Count * WindTransport.TickSeconds).ToString("F2")
                + " s, apex " + apex.ToString("F2") + " m, speed " + impactSpeed.ToString("F1") + " m/s, " + joules.ToString("F0") + " J)";
        }

        private Vector3 LastDirection()
        {
            if (points.Count < 2) return Vector3.zero;
            Vector3 a = points[Mathf.Max(0, points.Count - 2 - WindTransport.ReboundTicks)];
            Vector3 b = points[points.Count - 1 - Mathf.Min(WindTransport.ReboundTicks, points.Count - 1)];
            Vector3 d = new Vector3(b.x - a.x, 0f, b.z - a.z);
            return d.sqrMagnitude > 1e-6f ? d : new Vector3(points[points.Count - 1].x - points[0].x, 0f, points[points.Count - 1].z - points[0].z);
        }

                private void LandingDamage(Thing thing, LocalAtmosphereSettings s)
        {
            float ke = 0.5f * mass * (0.5f * impactSpeed * impactSpeed + 2f * WindTransport.Gravity * apex);
            DamageItem(thing, ke / Mathf.Max(1f, s.WindTransportItemJoulesPerHp), Mathf.Clamp01(s.WindTransportItemLandingMaxFraction));
        }

        private static void DamageItem(Thing thing, float amount, float maxFraction)
        {
            Thing target = thing is MinifiedThing minified && minified.InnerThing != null ? minified.InnerThing : thing;
            if (!target.def.useHitPoints || amount < 1f) return;
            int damage = Mathf.Min(Mathf.FloorToInt(amount), Mathf.FloorToInt(target.MaxHitPoints * maxFraction));
            if (damage <= 0) return;
            target.HitPoints -= damage;
            if (target.HitPoints <= 0) thing.Destroy(DestroyMode.Vanish);
        }

                internal static void ApplyBluntHits(Pawn pawn, float total, Vector3 direction, string devCause = null)
        {
            ApplyHits(pawn, total, direction, DamageDefOf.Blunt, devCause);
        }

                internal static void ApplyHits(Pawn pawn, float total, Vector3 direction, DamageDef def, string devCause = null)
        {
            if (devCause != null && Prefs.DevMode)
                Log.Message("[AtmosphereOverhaul] Wind injury: " + pawn.LabelShort + " takes " + Mathf.Floor(total).ToString("F0")
                    + " HP " + def.defName + " (before armour): " + devCause);
            float angle = direction.sqrMagnitude > 1e-6f ? direction.AngleFlat() : -1f;
            int guard = 0;
            while (total >= 1f && !pawn.Dead && guard++ < 64)
            {
                float amount = Mathf.Min(MaxHitDamage, Mathf.Floor(total));
                total -= amount;
                DamageInfo info = new DamageInfo(def, amount, amount * 0.015f, angle);
                info.SetBodyRegion(BodyPartHeight.Undefined, BodyPartDepth.Outside);
                pawn.TakeDamage(info);
            }
        }

        private static AtmosphereOverhaul.Buildings.CompPairedJet RunningJetAt(Map map, IntVec3 inlet)
        {
            if (!inlet.InBounds(map)) return null;
            AtmosphereMapComponent atmosphere = map.GetComponent<AtmosphereMapComponent>();
            return atmosphere != null ? atmosphere.RunningJetAtInlet(map.cellIndices.CellToIndex(inlet)) : null;
        }

                private static void DamageJet(AtmosphereOverhaul.Buildings.CompPairedJet jet, float fraction, float breakdownChance, Map map)
        {
            Thing building = jet.parent;
            if (building == null || building.Destroyed) return;
            Vector3 at = building.TrueCenter();
            FleckMaker.ThrowMicroSparks(at, map);
            FleckMaker.ThrowSmoke(at, map, 1.5f);
            SoundDef sound = building.def.soundImpactDefault ?? SoundDefOf.BulletImpact_Ground;
            if (sound != null) sound.PlayOneShot(new TargetInfo(building.Position, map));
            float amount = Mathf.Floor(building.MaxHitPoints * fraction);
            if (amount >= 1f) building.TakeDamage(new DamageInfo(DamageDefOf.Blunt, amount));
            if (!building.Destroyed && Rand.Value < breakdownChance)
            {
                CompBreakdownable breakdown = building.TryGetComp<CompBreakdownable>();
                if (breakdown != null && !breakdown.BrokenDown) breakdown.DoBreakdown();
            }
        }

                private void PlaceScattered(Thing thing, Map map)
        {
            Vector2 dir = Vector2.zero;
            if (points.Count >= 2)
            {
                Vector3 a = points[Mathf.Max(0, points.Count - 2 - WindTransport.ReboundTicks)];
                Vector3 b = points[points.Count - 1];
                dir = new Vector2(b.x - a.x, b.z - a.z);
            }
            if (thing.stackCount >= 3 && dir.sqrMagnitude > 1e-6f && outcome == WindTransport.Outcome.Land)
            {
                dir.Normalize();
                int third = thing.stackCount / 3;
                Thing left = thing.SplitOff(third);
                Thing right = thing.SplitOff(third);
                PlaceOrVanish(left, map, Offset(map, restCell, Rotate(dir, 40f)));
                PlaceOrVanish(right, map, Offset(map, restCell, Rotate(dir, -40f)));
            }
            PlaceOrVanish(thing, map, restCell);
        }

        private Thing PlaceOrVanish(Thing thing, Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map)) cell = Position;
            if (GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near, out Thing placed))
            {
                if (fireSize > 0f && placed != null && placed.Spawned)
                    FireUtility.TryStartFireIn(placed.Position, map, fireSize, null);
                return placed;
            }
            thing.Destroy(DestroyMode.Vanish);
            return null;
        }

        private static IntVec3 Offset(Map map, IntVec3 cell, Vector2 dir)
        {
            IntVec3 c = new IntVec3(cell.x + Mathf.RoundToInt(dir.x), 0, cell.z + Mathf.RoundToInt(dir.y));
            if (!c.InBounds(map) || !c.Standable(map) || WindTransport.IsLossTerrain(c.GetTerrain(map))) return cell;
            return c;
        }

        private static Vector2 Rotate(Vector2 v, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(r), sin = Mathf.Sin(r);
            return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }

        private static void PlayImpact(Map map, Thing target, IntVec3 cell)
        {
            Vector3 at = cell.ToVector3Shifted();
            FleckMaker.ThrowDustPuff(at, map, 1f);
            SoundDef sound = target != null && target.def.soundImpactDefault != null ? target.def.soundImpactDefault : SoundDefOf.BulletImpact_Ground;
            if (sound != null) sound.PlayOneShot(new TargetInfo(cell, map));
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            try
            {
                Thing carried = Carried;
                if (carried != null && !carried.Destroyed)
                {
                    if (carried is Corpse corpse) corpse.DynamicDrawPhaseAt(phase, DrawPos);
                    else if (carried is Pawn pawn) pawn.DynamicDrawPhaseAt(phase, DrawPos);
                }
                base.DynamicDrawPhaseAt(phase, drawLoc, flip);
            }
            catch (System.Exception) { }
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            try { DrawFlight(); }
            catch (System.Exception) { }
        }

        private void DrawFlight()
        {
            Thing thing = Carried;
            if (thing == null) return;
            Vector3 pos = DrawPos;
            float angle = CurrentAngle;
            if (thing is MinifiedThing minified && minified.InnerThing != null)
            {
                if (crateGraphic == null)
                {
                    Vector2 size = minified.InnerThing.def.size.ToVector2();
                    float scale = Mathf.Min(1f, 1.1f / Mathf.Max(size.x, size.y));
                    crateGraphic = GraphicDatabase.Get<Graphic_Single>("Things/Item/Minified/CrateFront", ShaderDatabase.Cutout,
                        size * scale * 1.16f, Color.white);
                }
                minified.Graphic.Draw(pos, Rot4.North, minified, angle);
                crateGraphic.Draw(pos + Altitudes.AltIncVect * 0.1f, Rot4.North, minified, angle);
            }
            else if (!(thing is Corpse) && !(thing is Pawn))
            {
                thing.Graphic.Draw(pos, thing.Rotation, thing, angle);
            }
            Skyfaller.DrawDropSpotShadow(GroundPos, Rot4.North, ShadowMaterial, new Vector2(0.7f, 0.7f),
                Mathf.RoundToInt(CurrentHeight * 40f));
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            base.Destroy(mode);
            innerContainer.ClearAndDestroyContents();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            Scribe_Collections.Look(ref points, "points", LookMode.Value);
            Scribe_Values.Look(ref age, "age", 0);
            Scribe_Values.Look(ref outcome, "outcome", WindTransport.Outcome.Land);
            Scribe_Values.Look(ref restCell, "restCell", IntVec3.Invalid);
            Scribe_Values.Look(ref targetCell, "targetCell", IntVec3.Invalid);
            Scribe_Values.Look(ref impactSpeed, "impactSpeed", 0f);
            Scribe_Values.Look(ref apex, "apex", 0f);
            Scribe_Values.Look(ref exitHeading, "exitHeading", 0f);
            Scribe_Values.Look(ref mass, "mass", 0f);
            Scribe_Values.Look(ref spinDegPerSec, "spin", 0f);
            Scribe_Values.Look(ref startAngle, "startAngle", 0f);
            Scribe_Values.Look(ref fireSize, "fireSize", 0f);
            Scribe_Values.Look(ref excess, "excess", 0f);
            Scribe_Values.Look(ref pawnWasDrafted, "pawnWasDrafted", false);
            Scribe_Values.Look(ref pawnWasSelected, "pawnWasSelected", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && points == null) points = new List<Vector3>();
        }
    }
}
