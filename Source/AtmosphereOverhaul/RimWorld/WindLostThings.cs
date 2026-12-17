using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed class WindLostThings : WorldComponent
    {
        private const int MaxPerTile = 200;
        private const int MaxTotal = 1000;
        private const int DayTicks = 60000;
        private const int EdgeDepth = 15;

        private sealed class Entry : IExposable, IThingHolder
        {
            public ThingOwner<Thing> Container;
            public PlanetTile Tile = PlanetTile.Invalid;
            public PlanetTile Source = PlanetTile.Invalid;
            public int LostTick;

            public Entry()
            {
                Container = new ThingOwner<Thing>(this);
            }

            public Thing Thing => Container.Count > 0 ? Container[0] : null;
            public IThingHolder ParentHolder => null;
            public ThingOwner GetDirectlyHeldThings() => Container;

            public void GetChildHolders(List<IThingHolder> outChildren)
            {
                ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
            }

            public void ExposeData()
            {
                Scribe_Deep.Look(ref Container, "container", this);
                Scribe_Values.Look(ref Tile, "tile", PlanetTile.Invalid);
                Scribe_Values.Look(ref Source, "source", PlanetTile.Invalid);
                Scribe_Values.Look(ref LostTick, "lostTick", 0);
            }
        }

                private sealed class PawnEntry : IExposable, IThingHolder
        {
            public ThingOwner<Thing> Container;
            public int MapId = -1;
            public IntVec3 ExitCell = IntVec3.Invalid;
            public int LostTick;
            public int ReturnTick;
            public float Chance;

            public PawnEntry()
            {
                Container = new ThingOwner<Thing>(this);
            }

            public Pawn Pawn => Container.Count > 0 ? Container[0] as Pawn : null;
            public IThingHolder ParentHolder => null;
            public ThingOwner GetDirectlyHeldThings() => Container;

            public void GetChildHolders(List<IThingHolder> outChildren)
            {
                ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
            }

            public void ExposeData()
            {
                Scribe_Deep.Look(ref Container, "container", this);
                Scribe_Values.Look(ref MapId, "mapId", -1);
                Scribe_Values.Look(ref ExitCell, "exitCell", IntVec3.Invalid);
                Scribe_Values.Look(ref LostTick, "lostTick", 0);
                Scribe_Values.Look(ref ReturnTick, "returnTick", 0);
                Scribe_Values.Look(ref Chance, "chance", 0f);
            }
        }

        private const int ReturnCheckTicks = 250;

        private List<Entry> entries = new List<Entry>();
        private List<PawnEntry> pawnEntries = new List<PawnEntry>();
        private int lastDecayDay = -1;

                public static void AddPawn(Map map, Pawn pawn, float heading, IntVec3 exitCell, bool sweptAway, bool vacuum)
        {
            WindLostThings store = Find.World != null ? Find.World.GetComponent<WindLostThings>() : null;
            bool colony = pawn.Faction == Faction.OfPlayer || pawn.IsPrisonerOfColony;
            string name = pawn.LabelShortCap;
            TargetInfo where = exitCell.IsValid && exitCell.InBounds(map) ? new TargetInfo(exitCell, map) : TargetInfo.Invalid;
            if (vacuum)
            {
                if (colony)
                    Find.LetterStack.ReceiveLetter("AO_WindTransport_VoidLabel".Translate(), "AO_WindTransport_VoidText".Translate(name),
                        LetterDefOf.NegativeEvent, where);
                LoseForever(pawn);
                return;
            }
            if (ModsConfig.AnomalyActive && pawn.IsEntity)
            {
                Messages.Message("AO_WindTransport_EntityEscaped".Translate(name), where, MessageTypeDefOf.NeutralEvent, false);
                NotifyLordLost(pawn);
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
                return;
            }
            if (!colony || store == null)
            {
                NotifyLordLost(pawn);
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Decide);
                return;
            }

            LocalAtmosphereSettings s = AtmosphereTuningSettings();
            float minHours = Mathf.Max(0f, s.WindTransportReturnMinHours);
            float maxHours = Mathf.Max(minHours, s.WindTransportReturnMaxHours);
            float health = pawn.health != null && pawn.health.summaryHealth != null ? pawn.health.summaryHealth.SummaryHealthPercent : 1f;
            float moving = pawn.health != null && pawn.health.capacities != null ? pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving) : 0f;
            if (pawn.Downed) moving = 0f;
            int now = Find.TickManager.TicksGame;
            PawnEntry entry = new PawnEntry
            {
                MapId = map.uniqueID,
                ExitCell = exitCell,
                LostTick = now,
                ReturnTick = now + Mathf.RoundToInt(Rand.Range(minHours, maxHours) * 2500f),
                Chance = Mathf.Clamp01(Mathf.Clamp01(s.WindTransportReturnChance) * health * Mathf.Clamp01(moving))
            };
            if (!entry.Container.TryAdd(pawn, false))
            {
                LoseForever(pawn);
                return;
            }
            store.pawnEntries.Add(entry);
            Find.LetterStack.ReceiveLetter(
                (sweptAway ? "AO_WindTransport_SweptLabel" : "AO_WindTransport_OffMapLabel").Translate(),
                (sweptAway ? "AO_WindTransport_SweptText" : "AO_WindTransport_OffMapText").Translate(name),
                LetterDefOf.NegativeEvent, where);
        }

                public static bool AnyColonistPending()
        {
            WindLostThings store = Find.World != null ? Find.World.GetComponent<WindLostThings>() : null;
            if (store != null)
            {
                for (int i = 0; i < store.pawnEntries.Count; i++)
                {
                    Pawn p = store.pawnEntries[i].Pawn;
                    if (p != null && p.IsFreeColonist) return true;
                }
            }
            ThingDef flyer = WindTransport.FlyerDef;
            List<Map> maps = Find.Maps;
            if (flyer == null || maps == null) return false;
            for (int m = 0; m < maps.Count; m++)
            {
                List<Thing> flyers = maps[m].listerThings.ThingsOfDef(flyer);
                for (int i = 0; i < flyers.Count; i++)
                    if (flyers[i] is WindBorneThing w && w.Carried is Pawn p && p.IsFreeColonist) return true;
            }
            return false;
        }

        private static void NotifyLordLost(Pawn pawn)
        {
            global::Verse.AI.Group.Lord lord = global::Verse.AI.Group.LordUtility.GetLord(pawn);
            if (lord != null) lord.Notify_PawnLost(pawn, global::Verse.AI.Group.PawnLostCondition.ExitedMap);
        }

                private static void LoseForever(Pawn pawn)
        {
            NotifyLordLost(pawn);
            if (!pawn.Destroyed && !Find.WorldPawns.Contains(pawn))
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
        }

        private void TickReturns(int now)
        {
            for (int i = pawnEntries.Count - 1; i >= 0; i--)
            {
                PawnEntry entry = pawnEntries[i];
                Pawn pawn = entry.Pawn;
                if (pawn == null)
                {
                    pawnEntries.RemoveAt(i);
                    continue;
                }
                if (now < entry.ReturnTick) continue;
                entry.Container.Remove(pawn);
                pawnEntries.RemoveAt(i);
                Map map = null;
                List<Map> maps = Find.Maps;
                for (int m = 0; m < maps.Count; m++)
                    if (maps[m].uniqueID == entry.MapId) { map = maps[m]; break; }
                if (map != null && Rand.Value < entry.Chance && TryFindReturnCell(map, entry.ExitCell, out IntVec3 cell))
                {
                    CatchUpNeeds(pawn, now - entry.LostTick);
                    GenSpawn.Spawn(pawn, cell, map);
                    if (Find.GameEnder != null) Find.GameEnder.CheckOrUpdateGameOver();
                    Messages.Message("AO_WindTransport_Returned".Translate(pawn.LabelShortCap), pawn, MessageTypeDefOf.PositiveEvent, false);
                }
                else
                {
                    Find.LetterStack.ReceiveLetter("AO_WindTransport_LostLabel".Translate(), "AO_WindTransport_LostText".Translate(pawn.LabelShortCap),
                        LetterDefOf.NegativeEvent);
                    LoseForever(pawn);
                    if (Find.GameEnder != null) Find.GameEnder.CheckOrUpdateGameOver();
                }
            }
        }

        private static bool TryFindReturnCell(Map map, IntVec3 exitCell, out IntVec3 cell)
        {
            if (exitCell.IsValid && exitCell.InBounds(map)
                && CellFinder.TryFindRandomCellNear(exitCell, map, EdgeDepth, c => c.Standable(map) && !c.Fogged(map), out cell))
                return true;
            return CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && !c.Fogged(map), map, 0f, out cell);
        }

                private static void CatchUpNeeds(Pawn pawn, int ticks)
        {
            if (pawn.needs == null || ticks <= 0) return;
            if (pawn.needs.food != null) pawn.needs.food.CurLevel = Mathf.Max(0f, pawn.needs.food.CurLevel - pawn.needs.food.FoodFallPerTick * ticks);
            if (pawn.needs.rest != null) pawn.needs.rest.CurLevel = Mathf.Max(0f, pawn.needs.rest.CurLevel - pawn.needs.rest.RestFallPerTick * ticks);
        }
        private static readonly List<PlanetTile> TmpNeighbours = new List<PlanetTile>();

        public WindLostThings(World world) : base(world)
        {
        }

                public static void Add(Map map, Thing thing, float heading)
        {
            WindLostThings store = Find.World != null ? Find.World.GetComponent<WindLostThings>() : null;
            PlanetTile tile = store != null ? NeighbourInDirection(map.Tile, heading) : PlanetTile.Invalid;
            if (store == null || !tile.Valid)
            {
                thing.Destroy(DestroyMode.Vanish);
                return;
            }
            Entry entry = new Entry { Tile = tile, Source = map.Tile, LostTick = Find.TickManager.TicksGame };
            if (!entry.Container.TryAdd(thing, false))
            {
                thing.Destroy(DestroyMode.Vanish);
                return;
            }
            store.entries.Add(entry);
            store.EnforceCaps(tile);
        }

        private static PlanetTile NeighbourInDirection(PlanetTile from, float heading)
        {
            if (!from.Valid || Find.WorldGrid == null) return PlanetTile.Invalid;
            TmpNeighbours.Clear();
            Find.WorldGrid.GetTileNeighbors(from, TmpNeighbours);
            PlanetTile best = PlanetTile.Invalid;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < TmpNeighbours.Count; i++)
            {
                float delta = Mathf.Abs(Mathf.DeltaAngle(heading, Find.WorldGrid.GetHeadingFromTo(from, TmpNeighbours[i])));
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = TmpNeighbours[i];
                }
            }
            return best;
        }

        private void EnforceCaps(PlanetTile tile)
        {
            int onTile = 0;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].Tile != tile) continue;
                onTile++;
                if (onTile > MaxPerTile) RemoveAt(i);
            }
            while (entries.Count > MaxTotal) RemoveAt(0);
        }

        private void RemoveAt(int i)
        {
            entries[i].Container.ClearAndDestroyContents(DestroyMode.Vanish);
            entries.RemoveAt(i);
        }

        public override void WorldComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (pawnEntries.Count > 0 && now % ReturnCheckTicks == 0) TickReturns(now);
            if (entries.Count == 0) return;
            int day = now / DayTicks;
            if (day == lastDecayDay) return;
            lastDecayDay = day;
            float halfLife = Mathf.Max(0.1f, AtmosphereTuningSettings().WindTransportLostHalfLifeDays);
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                Thing thing = entries[i].Thing;
                if (thing == null || thing.Destroyed)
                {
                    entries.RemoveAt(i);
                    continue;
                }
                float hpFraction = thing.def.useHitPoints ? thing.HitPoints / (float)Mathf.Max(1, thing.MaxHitPoints) : 1f;
                float survive = Mathf.Pow(0.5f, 1f / (halfLife * Mathf.Max(0.1f, hpFraction)));
                if (WindStructuralLoad.Hash01(thing.thingIDNumber, day, 0, 0x5851F42Du) >= survive)
                {
                    RemoveAt(i);
                    continue;
                }
                if (thing.def.useHitPoints)
                {
                    int loss = GenMath.RoundRandom(thing.GetStatValue(StatDefOf.DeteriorationRate));
                    if (loss > 0)
                    {
                        thing.HitPoints -= loss;
                        if (thing.HitPoints <= 0) RemoveAt(i);
                    }
                }
            }
        }

                public static void Deliver(Map map)
        {
            WindLostThings store = Find.World != null ? Find.World.GetComponent<WindLostThings>() : null;
            if (store == null || store.entries.Count == 0) return;
            float findChance = Mathf.Clamp01(AtmosphereTuningSettings().WindTransportLostFindChance);
            List<Thing> found = null;
            for (int i = store.entries.Count - 1; i >= 0; i--)
            {
                Entry entry = store.entries[i];
                if (entry.Tile != map.Tile) continue;
                Thing thing = entry.Thing;
                if (thing == null || Rand.Value >= findChance)
                {
                    store.RemoveAt(i);
                    continue;
                }
                entry.Container.Remove(thing);
                store.entries.RemoveAt(i);
                IntVec3 cell = EdgeCell(map, Find.WorldGrid.GetHeadingFromTo(map.Tile, entry.Source));
                if (GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near, out Thing placed) && placed != null)
                {
                    if (found == null) found = new List<Thing>();
                    found.Add(placed);
                }
                else if (!thing.Destroyed)
                {
                    thing.Destroy(DestroyMode.Vanish);
                }
            }
            if (found != null && map.IsPlayerHome)
                Messages.Message("AO_WindTransport_Found".Translate(), new LookTargets(found), MessageTypeDefOf.NeutralEvent, false);
        }

                private static IntVec3 EdgeCell(Map map, float heading)
        {
            IntVec3 size = map.Size;
            int along = Rand.Range(0, 1 << 30);
            int depth = Rand.Range(0, EdgeDepth);
            float h = (heading % 360f + 360f) % 360f;
            if (h >= 315f || h < 45f) return new IntVec3(along % size.x, 0, Mathf.Max(0, size.z - 1 - depth));
            if (h < 135f) return new IntVec3(Mathf.Max(0, size.x - 1 - depth), 0, along % size.z);
            if (h < 225f) return new IntVec3(along % size.x, 0, Mathf.Min(size.z - 1, depth));
            return new IntVec3(Mathf.Min(size.x - 1, depth), 0, along % size.z);
        }

        private static LocalAtmosphereSettings AtmosphereTuningSettings()
        {
            Map map = Find.CurrentMap ?? (Find.Maps != null && Find.Maps.Count > 0 ? Find.Maps[0] : null);
            AtmosphereMapComponent component = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            return component != null && component.Settings != null ? component.Settings : LocalAtmosphereSettings.Default;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            Scribe_Collections.Look(ref pawnEntries, "pawnEntries", LookMode.Deep);
            Scribe_Values.Look(ref lastDecayDay, "lastDecayDay", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (entries == null) entries = new List<Entry>();
                entries.RemoveAll(e => e == null || e.Thing == null);
                if (pawnEntries == null) pawnEntries = new List<PawnEntry>();
                pawnEntries.RemoveAll(e => e == null || e.Pawn == null);
            }
        }
    }

        public sealed class WindLostThingsMapHook : MapComponent
    {
        public WindLostThingsMapHook(Map map) : base(map)
        {
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            if (Find.TickManager != null && Find.TickManager.TicksGame - map.generationTick <= 2)
                WindLostThings.Deliver(map);
        }
    }
}
