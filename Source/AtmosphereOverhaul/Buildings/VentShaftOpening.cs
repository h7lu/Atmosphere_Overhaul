using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace AtmosphereOverhaul.Buildings
{
        public partial class CompVentShaft : IThingHolder
    {
        private ThingOwner<Thing> innerContainer;
        private bool protectionIntact = true;
        private int lastInspectionTick = -1;
        private int inspectionEndTick = -1;
        private bool jammed;

        private Faction assaultFaction;
        private float assaultPoints;
        private int assaultEmergeTick = -1, assaultNextSmokeTick = -1, assaultSmokeLeft;
        private bool assaultToxic;

        private static JobDef inspectJob;
        private static Texture2D inspectIcon, recallIcon;

        public CompVentShaft() { innerContainer = new ThingOwner<Thing>(this); }

        public ThingOwner GetDirectlyHeldThings() { return innerContainer; }
        public void GetChildHolders(List<IThingHolder> outChildren) { ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, innerContainer); }

        internal bool Occupied { get { return innerContainer.Count > 0; } }
        internal bool AssaultPending { get { return assaultEmergeTick >= 0; } }
                internal bool Locked { get { return Occupied || jammed || AssaultPending; } }
        internal bool ProtectionIntact { get { return protectionIntact; } }

        private Pawn Inspector
        {
            get
            {
                for (int i = 0; i < innerContainer.Count; i++) if (innerContainer[i] is Pawn p) return p;
                return null;
            }
        }

        private static JobDef InspectJob { get { return inspectJob ?? (inspectJob = DefDatabase<JobDef>.GetNamed("AO_InspectShaft")); } }

        private void SpawnOpening()
        {
            if (lastInspectionTick < 0) lastInspectionTick = Find.TickManager.TicksGame;
        }

        private void ExposeOpening()
        {
            Scribe_Deep.Look(ref innerContainer, "inspector", this);
            Scribe_Values.Look(ref protectionIntact, "protectionIntact", true);
            Scribe_Values.Look(ref lastInspectionTick, "lastInspectionTick", -1);
            Scribe_Values.Look(ref inspectionEndTick, "inspectionEndTick", -1);
            Scribe_Values.Look(ref jammed, "jammed", false);
            Scribe_References.Look(ref assaultFaction, "assaultFaction");
            Scribe_Values.Look(ref assaultPoints, "assaultPoints", 0f);
            Scribe_Values.Look(ref assaultEmergeTick, "assaultEmergeTick", -1);
            Scribe_Values.Look(ref assaultNextSmokeTick, "assaultNextSmokeTick", -1);
            Scribe_Values.Look(ref assaultSmokeLeft, "assaultSmokeLeft", 0);
            Scribe_Values.Look(ref assaultToxic, "assaultToxic", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && innerContainer == null) innerContainer = new ThingOwner<Thing>(this);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && AssaultPending && assaultFaction == null) assaultEmergeTick = -1;
        }

                public override void CompTick()
        {
            base.CompTick();
            if (innerContainer.Count > 0) innerContainer.DoTick();
            if (!parent.Spawned) return;
            int now = Find.TickManager.TicksGame;
            if (inspectionEndTick >= 0 && now >= inspectionEndTick) FinishInspection(false);
            if (AssaultPending) TickAssault(now);
            if (parent.IsHashIntervalTick(250)) RareTick();
        }

        private void TickOpening()
        {

            if (protectionIntact && Rand.MTBEventOccurs(Props.protectionBreakMtbDays, 60000f, 250f)) protectionIntact = false;
            if (jammed && !AssaultPending && parent.HitPoints >= parent.MaxHitPoints)
            {
                jammed = false;
                Messages.Message("AO_ShaftUnjammed".Translate(), parent, MessageTypeDefOf.PositiveEvent, false);
            }
        }

        private void DespawnOpening(Map map)
        {
            if (innerContainer.Count > 0) innerContainer.TryDropAll(parent.Position, map, ThingPlaceMode.Near);
            inspectionEndTick = -1;
        }

        internal AcceptanceReport CanAcceptInspector(Pawn pawn)
        {
            if (Occupied) return "AO_ShaftOccupied".Translate();
            if (AssaultPending) return "AO_ShaftAssaultActive".Translate();
            if (pawn != null && (pawn.Downed || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))) return false;
            return true;
        }

        internal void AcceptInspector(Pawn pawn)
        {
            if (!CanAcceptInspector(pawn).Accepted) return;
            bool selected = pawn.DeSpawnOrDeselect();
            if (!innerContainer.TryAddOrTransfer(pawn)) return;
            inspectionEndTick = Find.TickManager.TicksGame + Mathf.RoundToInt(Props.inspectionHours.RandomInRange * 2500f);
            mode = ModeOpen;
            UpdatePower();
            if (selected) Find.Selector.Select(parent, false, false);
        }

        private void OrderInspection(Pawn pawn)
        {
            Job job = JobMaker.MakeJob(InspectJob, parent);
            pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }

        private bool CanGo(Pawn p)
        {
            return p.Spawned && !p.Downed && !p.InMentalState && p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)
                && p.CanReach(parent, PathEndMode.Touch, Danger.Deadly);
        }

                private void FinishInspection(bool recalled)
        {
            Map map = parent.Map;
            Pawn inspector = Inspector;
            inspectionEndTick = -1;
            innerContainer.TryDropAll(parent.Position, map, ThingPlaceMode.Near);
            if (inspector == null || inspector.Dead) return;
            if (recalled)
            {
                Messages.Message("AO_ShaftInspectionRecalled".Translate(inspector.LabelShortCap), inspector, MessageTypeDefOf.NeutralEvent, false);
                return;
            }
            int now = Find.TickManager.TicksGame;
            float days = Mathf.Max(0f, (now - lastInspectionTick) / 60000f);
            bool breached = !protectionIntact;
            List<Thing> finds = GenerateFinds(days, breached);
            lastInspectionTick = now;
            protectionIntact = true;
            var lines = new List<string>();
            var look = new List<Thing> { inspector };
            foreach (Thing t in finds)
            {
                if (!PlaceFind(t, map)) continue;
                lines.Add(t.LabelCap);
                look.Add(t);
            }
            string text = lines.Count > 0
                ? (string)"AO_ShaftInspectionDoneText".Translate(inspector.LabelShortCap) + "\n" + lines.ToLineList("  - ")
                : (string)"AO_ShaftInspectionNothing".Translate(inspector.LabelShortCap);
            if (breached) text += "\n\n" + "AO_ShaftProtectionRepaired".Translate(inspector.LabelShortCap);
            Find.LetterStack.ReceiveLetter("AO_ShaftInspectionDoneLabel".Translate(), text,
                lines.Count > 0 ? LetterDefOf.PositiveEvent : LetterDefOf.NeutralEvent, new LookTargets(look));
        }

                private List<Thing> GenerateFinds(float days, bool breached)
        {
            var result = new List<Thing>();
            CompProperties_VentShaft p = Props;
            int rolls = Mathf.Clamp(1 + Mathf.FloorToInt(days / Mathf.Max(0.1f, p.daysPerFind)), 1, p.maxFinds);
            float good = Mathf.Clamp01(days / Mathf.Max(0.1f, p.daysForBestFinds)) * p.maxGoodShare;
            var parms = new ThingSetMakerParams { tile = parent.Map.Tile };
            for (int i = 0; i < rolls; i++)
            {
                ThingSetMakerDef set = breached && p.breachedFinds != null && Rand.Chance(p.breachedFindChance) ? p.breachedFinds
                    : p.goodFinds != null && Rand.Chance(good) ? p.goodFinds : p.commonFinds;
                if (set == null || set.root == null || !set.root.CanGenerate(parms)) continue;
                List<Thing> got;
                try { got = set.root.Generate(parms); }
                catch (Exception e) { Log.Warning("[AtmosphereOverhaul] Shaft find from " + set.defName + " failed: " + e.Message); continue; }
                foreach (Thing t in got)
                {
                    Thing find = t;
                    if (find is Pawn pawn && pawn.Dead)
                    {
                        find = pawn.Corpse;
                        if (find == null) continue;
                    }
                    else if (find.def.defName == "GoldenCube" && GoldenCubeExists(find.def))
                    {
                        find.Destroy();
                        continue;
                    }
                    if (!(find is Pawn) && !(find is Corpse) && find.def.useHitPoints && (find.def.IsApparel || find.def.IsWeapon))
                        find.HitPoints = Mathf.Max(1, Mathf.RoundToInt(find.MaxHitPoints * Rand.Range(0.3f, 0.8f)));
                    result.Add(find);
                }
            }
            return result;
        }

        private static bool GoldenCubeExists(ThingDef def)
        {
            foreach (Map m in Find.Maps) if (m.listerThings.ThingsOfDef(def).Count > 0) return true;
            return false;
        }

        private bool PlaceFind(Thing t, Map map)
        {
            if (t is Pawn pawn)
            {
                IntVec3 cell;
                if (!TryFindFieldCell(map, out cell)) return false;
                GenSpawn.Spawn(pawn, cell, map);
                if (!pawn.Downed) HealthUtility.DamageUntilDowned(pawn, false);
                return true;
            }
            return GenPlace.TryPlaceThing(t, parent.Position, map, ThingPlaceMode.Near);
        }

                private bool TryFindFieldCell(Map map, out IntVec3 cell)
        {
            CellRect rect = parent.OccupiedRect();
            return CellFinder.TryFindRandomCellNear(parent.Position, map, FieldReach,
                c => c.Standable(map) && !rect.Contains(c), out cell);
        }

        private const int FieldReach = 5;

        internal bool CanBeAssaulted { get { return parent.Spawned && !protectionIntact && !AssaultPending; } }

        internal void StartAssault(Faction faction, float points, bool smoke, bool toxic)
        {
            if (Occupied) FinishInspection(true);
            int now = Find.TickManager.TicksGame;
            assaultFaction = faction;
            assaultPoints = points;
            assaultToxic = toxic;
            assaultSmokeLeft = smoke ? Props.assaultSmokeBursts : 0;
            assaultNextSmokeTick = now + 30;
            assaultEmergeTick = now + (smoke ? Props.assaultEmergeDelayTicks : Props.assaultEmergeDelayTicks / 4);

            jammed = true;
            mode = ModeOpen;
            UpdatePower();
            int damage = Mathf.Min(parent.HitPoints - 1, Mathf.RoundToInt(parent.MaxHitPoints * Props.assaultJamDamage));
            if (damage > 0)
            {

                parent.HitPoints -= damage;
                if (parent is Building building) parent.Map.listerBuildingsRepairable.Notify_BuildingTookDamage(building);
            }
        }

        private void TickAssault(int now)
        {
            Map map = parent.Map;
            if (assaultSmokeLeft > 0 && now >= assaultNextSmokeTick)
            {
                assaultSmokeLeft--;
                assaultNextSmokeTick = now + Rand.RangeInclusive(40, 90);
                IntVec3 cell;
                if (TryFindFieldCell(map, out cell))
                {
                    GenExplosion.DoExplosion(cell, map, 3.5f, DamageDefOf.Smoke, null, postExplosionGasType: GasType.BlindSmoke);
                    if (assaultToxic && ModsConfig.BiotechActive && TryFindFieldCell(map, out cell))
                        GenExplosion.DoExplosion(cell, map, 2.9f, DamageDefOf.Smoke, null, postExplosionGasType: GasType.ToxGas);
                }
            }
            if (now < assaultEmergeTick) return;
            Faction faction = assaultFaction;
            float points = assaultPoints;
            assaultEmergeTick = -1;
            assaultFaction = null;
            assaultSmokeLeft = 0;
            if (faction == null || faction.defeated) return;
            var groupParms = new PawnGroupMakerParms
            {
                groupKind = PawnGroupKindDefOf.Combat,
                tile = map.Tile,
                faction = faction,
                points = Mathf.Max(points, faction.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat)),
                generateFightersOnly = true
            };
            List<Pawn> raiders = PawnGroupMakerUtility.GeneratePawns(groupParms, false).ToList();
            var spawned = new List<Pawn>();
            foreach (Pawn raider in raiders)
            {
                IntVec3 cell;
                if (!TryFindFieldCell(map, out cell)) { Find.WorldPawns.PassToWorld(raider, PawnDiscardDecideMode.Discard); continue; }
                GenSpawn.Spawn(raider, cell, map);
                spawned.Add(raider);
            }
            if (spawned.Count > 0)
                LordMaker.MakeNewLord(faction, new LordJob_AssaultColony(faction, true, true), map, spawned);
        }

        private IEnumerable<Gizmo> OpeningGizmos()
        {
            if (inspectIcon == null)
            {
                inspectIcon = ContentFinder<Texture2D>.Get("UI/Gizmos/ShaftInspect");
                recallIcon = ContentFinder<Texture2D>.Get("UI/Designators/Cancel");
            }
            if (Occupied)
            {
                yield return new Command_Action
                {
                    defaultLabel = "AO_ShaftRecall".Translate(),
                    defaultDesc = "AO_ShaftRecallDesc".Translate(),
                    icon = recallIcon,
                    action = () => FinishInspection(true)
                };
            }
            else
            {
                var inspect = new Command_Action
                {
                    defaultLabel = "AO_ShaftInspect".Translate(),
                    defaultDesc = "AO_ShaftInspectDesc".Translate(),
                    icon = inspectIcon,
                    action = () =>
                    {
                        var options = new List<FloatMenuOption>();
                        foreach (Pawn p in parent.Map.mapPawns.FreeColonistsSpawned)
                        {
                            Pawn pawn = p;
                            if (CanGo(pawn)) options.Add(new FloatMenuOption(pawn.LabelShortCap, () => OrderInspection(pawn), pawn, Color.white));
                        }
                        if (options.Count == 0) options.Add(new FloatMenuOption("AO_ShaftInspectNoOne".Translate(), null));
                        Find.WindowStack.Add(new FloatMenu(options));
                    }
                };
                AcceptanceReport ok = CanAcceptInspector(null);
                if (!ok.Accepted) inspect.Disable(ok.Reason);
                yield return inspect;
            }
            if (DebugSettings.ShowDevGizmos)
            {
                if (Occupied)
                    yield return new Command_Action { defaultLabel = "DEV: Finish inspection", action = () => FinishInspection(false) };
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Protection " + (protectionIntact ? "intact (break)" : "broken (repair)"),
                    action = () => protectionIntact = !protectionIntact
                };
                yield return new Command_Action { defaultLabel = "DEV: +10 days since inspection", action = () => lastInspectionTick -= 600000 };
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Abseiling assault",
                    action = () =>
                    {
                        protectionIntact = false;
                        IncidentDef def = DefDatabase<IncidentDef>.GetNamedSilentFail("AO_ShaftAbseiling");
                        if (def == null) return;
                        var parms = StorytellerUtility.DefaultParmsNow(def.category, parent.Map);
                        parms.forced = true;
                        def.Worker.TryExecute(parms);
                    }
                };
            }
        }

        public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption o in base.CompFloatMenuOptions(selPawn)) yield return o;
            if (selPawn == null || !selPawn.IsColonistPlayerControlled || parent.Faction != Faction.OfPlayer) yield break;
            AcceptanceReport ok = CanAcceptInspector(selPawn);
            if (!ok.Accepted)
            {
                if (!ok.Reason.NullOrEmpty()) yield return new FloatMenuOption("AO_ShaftInspectOption".Translate() + ": " + ok.Reason, null);
                yield break;
            }
            if (!selPawn.CanReach(parent, PathEndMode.Touch, Danger.Deadly)) yield break;
            yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("AO_ShaftInspectOption".Translate(),
                () => OrderInspection(selPawn)), selPawn, parent);
        }

        private string OpeningInspect()
        {
            var lines = new List<string>();
            Pawn inspector = Inspector;
            if (inspector != null && inspectionEndTick >= 0)
                lines.Add("AO_ShaftInspecting".Translate(inspector.LabelShortCap,
                    Mathf.Max(0, inspectionEndTick - Find.TickManager.TicksGame).ToStringTicksToPeriod()));
            if (jammed) lines.Add("AO_ShaftJammed".Translate());
            if (lastInspectionTick >= 0)
                lines.Add("AO_ShaftLastInspection".Translate((Find.TickManager.TicksGame - lastInspectionTick).ToStringTicksToPeriod()));
            if (DebugSettings.ShowDevGizmos) lines.Add("DEV: protection " + (protectionIntact ? "intact" : "broken"));
            return string.Join("\n", lines);
        }
    }

        public class JobDriver_InspectShaft : JobDriver
    {
        private CompVentShaft Shaft { get { return (job.targetA.Thing as ThingWithComps)?.GetComp<CompVentShaft>(); } }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => Shaft == null || !Shaft.CanAcceptInspector(pawn).Accepted);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(120).WithProgressBarToilDelay(TargetIndex.A).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
            Toil enter = ToilMaker.MakeToil("EnterShaft");
            enter.initAction = () => Shaft?.AcceptInspector(pawn);
            enter.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return enter;
        }
    }

        public class IncidentWorker_ShaftAbseiling : IncidentWorker
    {
        protected override bool CanFireNowSub(IncidentParms parms)
        {
            Map map = parms.target as Map;
            return map != null && Targets(map).Any() && Attackers().Any();
        }

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            Map map = parms.target as Map;
            if (map == null) return false;
            CompVentShaft shaft;
            if (!Targets(map).TryRandomElement(out shaft)) return false;
            Faction faction = parms.faction;
            if (faction == null || !Attackers().Contains(faction))
                if (!Attackers().TryRandomElement(out faction)) return false;
            float points = parms.points * shaft.Props.assaultPointsFactor;
            bool smoke = faction.def.techLevel >= TechLevel.Industrial;
            bool toxic = smoke && IsToxic(faction);
            shaft.StartAssault(faction, points, smoke, toxic);
            string text = "AO_ShaftAssaultText".Translate(faction.NameColored);
            if (smoke) text += " " + (toxic ? "AO_ShaftAssaultToxic" : "AO_ShaftAssaultSmoke").Translate();
            SendStandardLetter("AO_ShaftAssaultLabel".Translate(), text, LetterDefOf.ThreatBig, parms, new LookTargets(shaft.parent));
            return true;
        }

        private static IEnumerable<CompVentShaft> Targets(Map map)
        {
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                CompVentShaft s = b.GetComp<CompVentShaft>();
                if (s != null && s.CanBeAssaulted) yield return s;
            }
        }

        private static IEnumerable<Faction> Attackers()
        {
            foreach (Faction f in Find.FactionManager.AllFactionsListForReading)
                if (!f.IsPlayer && !f.defeated && !f.Hidden && !f.temporary && f.def.humanlikeFaction && f.HostileTo(Faction.OfPlayer)
                    && f.def.pawnGroupMakers != null && f.def.pawnGroupMakers.Any(m => m.kindDef == PawnGroupKindDefOf.Combat))
                    yield return f;
        }

        private static bool IsToxic(Faction faction)
        {
            if (!ModsConfig.BiotechActive) return false;
            if (faction.def.defName == "PirateWaster") return true;
            XenotypeDef waster = DefDatabase<XenotypeDef>.GetNamedSilentFail("Waster");
            return waster != null && faction.def.xenotypeSet != null && faction.def.xenotypeSet.Contains(waster);
        }
    }

        public class ThingSetMaker_ShaftWildAnimal : ThingSetMaker
    {
        public bool alive;
        public FloatRange corpseAgeRangeDays = new FloatRange(5f, 30f);

        private static PawnKindDef Pick(ThingSetMakerParams parms)
        {
            if (!parms.tile.HasValue) return null;
            BiomeDef biome = Find.WorldGrid[parms.tile.Value].PrimaryBiome;
            PawnKindDef kind;
            return biome != null && biome.AllWildAnimals.TryRandomElement(out kind) ? kind : null;
        }

        protected override bool CanGenerateSub(ThingSetMakerParams parms)
        {
            return parms.tile.HasValue && Find.WorldGrid[parms.tile.Value].PrimaryBiome?.AllWildAnimals.Any() == true;
        }

        protected override void Generate(ThingSetMakerParams parms, List<Thing> outThings)
        {
            PawnKindDef kind = Pick(parms);
            if (kind == null) return;
            Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, null, PawnGenerationContext.NonPlayer, parms.tile));
            outThings.Add(pawn);
            if (alive) return;
            pawn.Kill(null, null);
            if (pawn.Corpse == null) return;
            int age = Mathf.RoundToInt(corpseAgeRangeDays.RandomInRange * 60000f);
            pawn.Corpse.timeOfDeath = Find.TickManager.TicksGame - age;
            CompRottable rot = pawn.Corpse.TryGetComp<CompRottable>();
            if (rot != null) rot.RotProgress += age;
        }

        protected override IEnumerable<ThingDef> AllGeneratableThingsDebugSub(ThingSetMakerParams parms)
        {
            yield break;
        }
    }

        public class ThingSetMaker_ShaftChunks : ThingSetMaker
    {
        public IntRange countRange = new IntRange(2, 4);

        protected override bool CanGenerateSub(ThingSetMakerParams parms) { return parms.tile.HasValue; }

        protected override void Generate(ThingSetMakerParams parms, List<Thing> outThings)
        {
            if (!parms.tile.HasValue) return;
            var chunks = Find.World.NaturalRockTypesIn(parms.tile.Value)
                .Select(r => r.building?.mineableThing).Where(t => t != null).ToList();
            if (chunks.Count == 0) return;
            int n = countRange.RandomInRange;
            for (int i = 0; i < n; i++) outThings.Add(ThingMaker.MakeThing(chunks.RandomElement()));
        }

        protected override IEnumerable<ThingDef> AllGeneratableThingsDebugSub(ThingSetMakerParams parms)
        {
            yield break;
        }
    }
}
