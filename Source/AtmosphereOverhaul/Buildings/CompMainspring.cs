using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace AtmosphereOverhaul.Buildings
{
    public sealed class CompProperties_Mainspring : CompProperties
    {
        public int windingTicks = 180;
        public bool autoRewind = true;
        public CompProperties_Mainspring() { compClass = typeof(CompMainspring); }
        public override IEnumerable<string> ConfigErrors(ThingDef def)
        {
            foreach (string error in base.ConfigErrors(def)) yield return error;
            if (windingTicks <= 0) yield return "Mainspring windingTicks must be positive.";
            var fan = def.comps.OfType<CompProperties_SingleFieldFan>().FirstOrDefault();
            if (fan == null || fan.powerSource != FanPowerSource.StoredEnergy || fan.defaultPowerWatts <= 0f)
                yield return "Mainspring requires a stored-energy fan with positive default output.";
        }
    }

    public sealed class CompMainspring : ThingComp
    {
        private bool autoRewind;
        public CompProperties_Mainspring Props { get { return (CompProperties_Mainspring)props; } }
        public CompSingleFieldFan Fan { get { return parent.GetComp<CompSingleFieldFan>(); } }
        public bool AutoRewind { get { return autoRewind; } }
        public void SetAutoRewind(bool enabled) { autoRewind = enabled; }
        public bool NeedsWinding { get { return parent.Spawned && autoRewind && Fan != null
            && Fan.StoredEnergyJoules < Fan.OutputPowerWatts / 60f; } }
        public override void Initialize(CompProperties properties)
        { base.Initialize(properties); autoRewind = Props.autoRewind; }
        public override void PostExposeData()
        { base.PostExposeData(); Scribe_Values.Look(ref autoRewind, "mainspringAutoRewind", Props.autoRewind); }
        public void Rewind()
        { if (Fan != null) Fan.AddStoredEnergy(Fan.Props.storedEnergyCapacityJoules); }
        public override string CompInspectStringExtra()
        { return "AO_MainspringStatus".Translate(autoRewind ? "On".Translate() : "Off".Translate()); }
    }

    public sealed class WorkGiver_RewindFan : WorkGiver_Scanner
    {
        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            foreach (Building building in pawn.Map.listerBuildings.allBuildingsColonist)
                if (building.GetComp<CompMainspring>()?.NeedsWinding == true) yield return building;
        }
        public override PathEndMode PathEndMode { get { return PathEndMode.Touch; } }
        public override bool HasJobOnThing(Pawn pawn, Thing thing, bool forced = false)
        {
            return thing.Faction == pawn.Faction && !thing.IsForbidden(pawn)
                && !thing.IsBurning() && thing.TryGetComp<CompMainspring>()?.NeedsWinding == true
                && pawn.CanReserveAndReach(thing, PathEndMode.Touch, Danger.Some, 1, -1, null, forced);
        }
        public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
        { return JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("AO_RewindFan"), thing); }
    }

    public sealed class JobDriver_RewindFan : JobDriver
    {
        private CompMainspring Spring { get { return job.targetA.Thing.TryGetComp<CompMainspring>(); } }
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        { return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed); }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => Spring == null || !Spring.NeedsWinding || job.targetA.Thing.IsBurning());
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil wind = Toils_General.Wait(Spring.Props.windingTicks, TargetIndex.A);
            wind.FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
            wind.WithProgressBarToilDelay(TargetIndex.A);
            yield return wind;
            Toil finish = ToilMaker.MakeToil("RewindMainspring");
            finish.initAction = () => Spring.Rewind();
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finish;
        }
    }
}
