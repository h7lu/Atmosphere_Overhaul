using System.Collections.Generic;
using Pawn = Verse.Pawn;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld.Planet;
using Verse;
using BiomeDef = global::RimWorld.BiomeDef;
using BiomeDefOf = global::RimWorld.BiomeDefOf;
using Faction = global::RimWorld.Faction;
using LetterDefOf = global::RimWorld.LetterDefOf;

namespace AtmosphereOverhaul.RimWorld.Global
{

    public sealed partial class GlobalAtmosphereWorldComponent
    {
        private const byte FormCover = 230, RemoveCover = 128;
        private const int TicksPerDay = 60000, NoticeTicks = 2 * TicksPerDay;
        private const float WarnDays = 5f, UrgentDays = 2f;

        internal bool[] BakedSeaIce;
        internal static int SeaIceBiomeVersion;
        private int lastSeaIceSyncDay = -1;
        private Dictionary<int, SeaIceWatch> seaIceWatches = new Dictionary<int, SeaIceWatch>();

        private sealed class SeaIceWatch
        {
            public float LastCover = -1f;
            public int LastDay = -1, WarnedTick = -1, UrgentTick = -1;
        }

        private void SyncSeaIceBiomes(GlobalAtmosphereFrame frame)
        {
            if (frame == null || frame.EngineMode != GlobalClimateEngineMode.GpuAutodrive || Find.WorldGrid == null) return;
            PlanetLayer layer = Find.WorldGrid.Surface;
            if (layer == null || layer.TilesCount != frame.TileCount) return;
            BiomeDef ocean = BiomeDefOf.Ocean, seaIce = BiomeDefOf.SeaIce;
            if (ocean == null || seaIce == null) return;
            if (BakedSeaIce == null || BakedSeaIce.Length != layer.TilesCount)
            {

                BakedSeaIce = new bool[layer.TilesCount];
                for (int t = 0; t < layer.TilesCount; t++) BakedSeaIce[t] = layer[t]?.PrimaryBiome == seaIce;
                SeaIceBiomeVersion++;
            }
            int day = frame.FrameTick / TicksPerDay;
            if (day == lastSeaIceSyncDay) return;
            lastSeaIceSyncDay = day;
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : frame.FrameTick;

            Dictionary<int, List<WorldObject>> occupied = PlayerObjectsOnSurface(layer);
            UpdateSeaIceWarnings(layer, frame, occupied, day, now);

            int formed = 0, broken = 0;
            for (int t = 0; t < layer.TilesCount; t++)
            {
                Tile tile = layer[t];
                if (tile == null) continue;
                BiomeDef biome = tile.PrimaryBiome;
                byte cover = frame.SeaIceCover[t];
                if (biome == ocean && cover >= FormCover)
                {
                    tile.PrimaryBiome = seaIce; formed++; RecalculatePath(layer, t);
                }
                else if (biome == seaIce && cover < RemoveCover)
                {
                    if (occupied.TryGetValue(t, out List<WorldObject> objects))
                    {

                        SeaIceWatch watch = Watch(t);
                        if (watch.WarnedTick < 0) { Warn(objects, 0f, true); watch.WarnedTick = watch.UrgentTick = now; continue; }
                        if (now - watch.WarnedTick < NoticeTicks) continue;
                        tile.PrimaryBiome = ocean; broken++; RecalculatePath(layer, t);
                        var lost = new List<WorldObject>(objects);

                        LongEventHandler.QueueLongEvent(() => CollapseIntoSea(lost), "AtmosphereOverhaul_SeaIceCollapse", false, null);
                        seaIceWatches.Remove(t);
                    }
                    else
                    {
                        tile.PrimaryBiome = ocean; broken++; RecalculatePath(layer, t);
                    }
                }
            }
            if (formed + broken > 0)
            {
                SeaIceBiomeVersion++;
                Log.Message("[AtmosphereOverhaul] Sea-ice biome sync (day " + day + "): " + formed + " tiles froze, " + broken + " broke up.");
            }
        }

        internal static List<WorldObject> PlayerObjectsOnSeaIce()
        {
            var result = new List<WorldObject>();
            PlanetLayer layer = Find.WorldGrid?.Surface;
            if (layer == null) return result;
            foreach (KeyValuePair<int, List<WorldObject>> pair in PlayerObjectsOnSurface(layer))
                if (layer[pair.Key]?.PrimaryBiome == BiomeDefOf.SeaIce) result.AddRange(pair.Value);
            return result;
        }

        internal void DebugCollapseSeaIce(WorldObject target)
        {
            PlanetLayer layer = Find.WorldGrid?.Surface;
            if (target == null || layer == null || !target.Tile.Valid || target.Tile.Layer != layer) return;
            int tileId = target.Tile.tileId;
            Tile tile = layer[tileId];
            if (tile == null || tile.PrimaryBiome != BiomeDefOf.SeaIce) return;
            tile.PrimaryBiome = BiomeDefOf.Ocean;
            RecalculatePath(layer, tileId);
            SeaIceBiomeVersion++;
            seaIceWatches.Remove(tileId);
            List<WorldObject> objects;
            if (!PlayerObjectsOnSurface(layer).TryGetValue(tileId, out objects)) objects = new List<WorldObject> { target };
            var lost = new List<WorldObject>(objects);
            LongEventHandler.QueueLongEvent(() => CollapseIntoSea(lost), "AtmosphereOverhaul_SeaIceCollapse", false, null);
        }

        private void UpdateSeaIceWarnings(PlanetLayer layer, GlobalAtmosphereFrame frame, Dictionary<int, List<WorldObject>> occupied, int day, int now)
        {
            BiomeDef seaIce = BiomeDefOf.SeaIce;
            var stale = new List<int>();
            foreach (int tileId in seaIceWatches.Keys) if (!occupied.ContainsKey(tileId)) stale.Add(tileId);
            foreach (int tileId in stale) seaIceWatches.Remove(tileId);
            foreach (KeyValuePair<int, List<WorldObject>> pair in occupied)
            {
                Tile tile = layer[pair.Key];
                if (tile == null || tile.PrimaryBiome != seaIce) continue;
                float cover = frame.SeaIceCover[pair.Key] / 255f;
                SeaIceWatch watch = Watch(pair.Key);
                float removeAt = RemoveCover / 255f;
                if (watch.LastCover >= 0f && watch.LastDay >= 0 && day > watch.LastDay)
                {
                    float slopePerDay = (cover - watch.LastCover) / (day - watch.LastDay);
                    float daysLeft = slopePerDay < -1e-4f ? (cover - removeAt) / -slopePerDay : float.PositiveInfinity;
                    if (daysLeft <= UrgentDays && watch.UrgentTick < 0) { Warn(pair.Value, daysLeft, true); watch.UrgentTick = now; if (watch.WarnedTick < 0) watch.WarnedTick = now; }
                    else if (daysLeft <= WarnDays && watch.WarnedTick < 0) { Warn(pair.Value, daysLeft, false); watch.WarnedTick = now; }
                    else if (slopePerDay > 0.02f && cover >= FormCover / 255f) { watch.WarnedTick = watch.UrgentTick = -1; }
                }
                watch.LastCover = cover; watch.LastDay = day;
            }
        }

        private SeaIceWatch Watch(int tileId)
        {
            if (!seaIceWatches.TryGetValue(tileId, out SeaIceWatch watch)) { watch = new SeaIceWatch(); seaIceWatches[tileId] = watch; }
            return watch;
        }

        private static Dictionary<int, List<WorldObject>> PlayerObjectsOnSurface(PlanetLayer layer)
        {
            var result = new Dictionary<int, List<WorldObject>>();
            Faction player = Faction.OfPlayer;
            if (Find.WorldObjects == null || player == null) return result;
            foreach (WorldObject o in Find.WorldObjects.AllWorldObjects)
            {
                if (o == null || o.Faction != player || !o.Tile.Valid || o.Tile.Layer != layer) continue;
                if (!(o is Settlement) && !(o is Caravan) && !(o is MapParent)) continue;
                if (!result.TryGetValue(o.Tile.tileId, out List<WorldObject> list)) { list = new List<WorldObject>(); result[o.Tile.tileId] = list; }
                list.Add(o);
            }
            return result;
        }

        private static void RecalculatePath(PlanetLayer layer, int tileId)
        {
            try { bool changed; Find.World.pathGrid.RecalculatePerceivedMovementDifficultyAt(layer.PlanetTileForID(tileId), out changed, null); }
            catch (System.Exception ex) { Log.WarningOnce("[AtmosphereOverhaul] Sea-ice path update failed: " + ex.Message, 0x51CE1CE); }
        }

        private static void Warn(List<WorldObject> objects, float daysLeft, bool urgent)
        {
            string names = Names(objects);
            string when = daysLeft <= 0f ? "AO_SeaIceWhen_Now".Translate().Resolve()
                : daysLeft < 1f ? "AO_SeaIceWhen_Day".Translate().Resolve()
                : "AO_SeaIceWhen_Days".Translate(daysLeft.ToString("F0")).Resolve();
            string label = (urgent ? "AO_SeaIceWarnUrgentLabel" : "AO_SeaIceWarnLabel").Translate();
            string text = (urgent ? "AO_SeaIceWarnUrgentText" : "AO_SeaIceWarnText").Translate(names, when);
            Find.LetterStack.ReceiveLetter(label, text, urgent ? LetterDefOf.ThreatBig : LetterDefOf.NegativeEvent, new LookTargets(objects));
        }

        private static void CollapseIntoSea(List<WorldObject> objects)
        {
            var people = new List<string>(); var animals = new List<string>(); var mechanoids = new List<string>();
            var places = new List<string>();
            foreach (WorldObject o in objects)
            {
                if (o == null || o.Destroyed) continue;
                places.Add(o.LabelCap);
                if (o is Caravan caravan)
                {
                    foreach (Pawn pawn in new List<Pawn>(caravan.PawnsListForReading)) { Classify(pawn, people, animals, mechanoids); caravan.RemovePawn(pawn); Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever); }
                    if (!caravan.Destroyed) caravan.Destroy();
                }
                else if (o is MapParent parent)
                {
                    if (parent.HasMap)
                        foreach (Pawn pawn in parent.Map.mapPawns.AllPawns)
                            if (!pawn.Dead && (pawn.Faction == Faction.OfPlayer || pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony))
                                Classify(pawn, people, animals, mechanoids);
                    parent.Destroy();
                }
            }
            if (places.Count == 0) return;
            string text = "AO_SeaIceLostText".Translate(string.Join(", ", places));
            if (people.Count + animals.Count + mechanoids.Count == 0) text += "\n\n" + "AO_SeaIceLostNobody".Translate();
            else
            {
                text += "\n\n" + "AO_SeaIceLostMissing".Translate();
                if (people.Count > 0) text += "\n\n" + "AO_SeaIceLostPeople".Translate() + "\n  " + string.Join("\n  ", people);
                if (animals.Count > 0) text += "\n\n" + "AO_SeaIceLostAnimals".Translate() + "\n  " + string.Join("\n  ", animals);
                if (mechanoids.Count > 0) text += "\n\n" + "AO_SeaIceLostMechanoids".Translate() + "\n  " + string.Join("\n  ", mechanoids);
            }
            Find.LetterStack.ReceiveLetter("AO_SeaIceLostLabel".Translate(), text, LetterDefOf.ThreatBig, LookTargets.Invalid);
            Find.GameEnder.CheckOrUpdateGameOver();
        }

        private static void Classify(Pawn pawn, List<string> people, List<string> animals, List<string> mechanoids)
        {
            if (pawn == null || pawn.Dead) return;
            string name = pawn.LabelCap;
            if (pawn.RaceProps.IsMechanoid) mechanoids.Add(name);
            else if (pawn.RaceProps.Animal) animals.Add(name);
            else people.Add(pawn.IsPrisonerOfColony ? "AO_SeaIceLostPrisoner".Translate(name).Resolve()
                : pawn.IsSlaveOfColony ? "AO_SeaIceLostSlave".Translate(name).Resolve() : name);
        }

        private static string Names(List<WorldObject> objects)
        {
            var names = new List<string>();
            foreach (WorldObject o in objects) names.Add(o.LabelCap);
            return string.Join(", ", names);
        }

        private void ExposeSeaIceWatches()
        {
            List<int> tiles = null; List<float> covers = null; List<int> days = null, warned = null, urgent = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                tiles = new List<int>(); covers = new List<float>(); days = new List<int>(); warned = new List<int>(); urgent = new List<int>();
                foreach (KeyValuePair<int, SeaIceWatch> pair in seaIceWatches)
                {
                    tiles.Add(pair.Key); covers.Add(pair.Value.LastCover); days.Add(pair.Value.LastDay);
                    warned.Add(pair.Value.WarnedTick); urgent.Add(pair.Value.UrgentTick);
                }
            }
            Scribe_Collections.Look(ref tiles, "aoSeaIceWatchTiles", LookMode.Value);
            Scribe_Collections.Look(ref covers, "aoSeaIceWatchCovers", LookMode.Value);
            Scribe_Collections.Look(ref days, "aoSeaIceWatchDays", LookMode.Value);
            Scribe_Collections.Look(ref warned, "aoSeaIceWatchWarned", LookMode.Value);
            Scribe_Collections.Look(ref urgent, "aoSeaIceWatchUrgent", LookMode.Value);
            Scribe_Values.Look(ref lastSeaIceSyncDay, "aoSeaIceLastSyncDay", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                seaIceWatches = new Dictionary<int, SeaIceWatch>();
                BakedSeaIce = null;
                if (tiles != null && covers != null && days != null && warned != null && urgent != null)
                    for (int i = 0; i < tiles.Count && i < covers.Count && i < days.Count && i < warned.Count && i < urgent.Count; i++)
                        seaIceWatches[tiles[i]] = new SeaIceWatch { LastCover = covers[i], LastDay = days[i], WarnedTick = warned[i], UrgentTick = urgent[i] };
            }
        }
    }
}
