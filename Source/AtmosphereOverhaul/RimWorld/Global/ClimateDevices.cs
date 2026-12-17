using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{

    internal sealed class ClimateDeviceRecord : IExposable
    {
        public string Handle, DefName;
        public byte Kind;
        public int TileId = -1, ThingId = -1;
        public float RadiusTiles, Strength;

        public bool Revealed;
        public int RevealFrameTick = -1, RemovedFrameTick = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Handle, "handle"); Scribe_Values.Look(ref DefName, "def");
            Scribe_Values.Look(ref Kind, "kind"); Scribe_Values.Look(ref TileId, "tile", -1); Scribe_Values.Look(ref ThingId, "thing", -1);
            Scribe_Values.Look(ref RadiusTiles, "radius"); Scribe_Values.Look(ref Strength, "strength");
            Scribe_Values.Look(ref Revealed, "revealed"); Scribe_Values.Look(ref RevealFrameTick, "revealTick", -1);
            Scribe_Values.Look(ref RemovedFrameTick, "removedTick", -1);
        }
    }

    internal static class ClimateDeviceKinds
    {
        public const byte Shift = 1;
        public const byte Shade = 2;
    }

    public sealed partial class GlobalAtmosphereWorldComponent
    {
        internal const string DeviceHandlePrefix = "AO.Device.";
        private const int DeviceSyncIntervalTicks = 250;
        private const int DeviceLeadFrames = 12;
        private const float DeviceKelvinPerHour = 5f;
        private const float SmokeSpewerTransmission = 0.6f;
        private const int DeferredLetterGiveUpTicks = 60000;

        private List<ClimateDeviceRecord> devices = new List<ClimateDeviceRecord>();

        private HashSet<int> hiddenDeviceThings = new HashSet<int>();
        private List<Quest> deferredQuests = new List<Quest>();
        private List<string> deferredDiscovery = new List<string>();
        private List<int> deferredTicks = new List<int>();
        private static readonly HashSet<int> HiddenSiteIds = new HashSet<int>();
        private static bool sendingDeferredLetter;
        private static ThingDef heatVentDef, smokeVentDef;
        private static bool ventDefsResolved;

        internal static bool IsHiddenSite(WorldObject site) => site != null && HiddenSiteIds.Count > 0 && HiddenSiteIds.Contains(site.ID);
        internal static bool IsHiddenDeviceThing(Thing thing)
            => thing != null && owner != null && owner.hiddenDeviceThings.Count > 0 && owner.hiddenDeviceThings.Contains(thing.thingIDNumber);

        internal static bool TryDeferQuestLetter(Quest quest, string discoveryMethod)
        {
            var component = owner;
            if (sendingDeferredLetter || component == null || quest == null || Find.TickManager == null
                || component.scheduler?.ActiveEngineMode != GlobalClimateEngineMode.GpuAutodrive) return false;
            bool any = false;
            foreach (QuestPart part in quest.PartsListForReading)
            {
                if (!(part is QuestPart_SpawnWorldObject spawn) || !(spawn.worldObject is Site site)) continue;
                foreach (SitePart sitePart in site.parts)
                {
                    Thing causer = sitePart.conditionCauser;
                    var comp = causer?.TryGetComp<CompCauseGameCondition>();
                    if (comp == null || !TryClassify(comp, out _, out _)) continue;
                    component.hiddenDeviceThings.Add(causer.thingIDNumber);
                    HiddenSiteIds.Add(site.ID);
                    any = true;
                }
            }
            if (!any) return false;
            quest.hiddenInUI = true;
            component.deferredQuests.Add(quest); component.deferredDiscovery.Add(discoveryMethod ?? string.Empty);
            component.deferredTicks.Add(Find.TickManager.TicksGame);
            return true;
        }

        private static bool TryClassify(CompCauseGameCondition comp, out byte kind, out float strength)
        {
            kind = 0; strength = 0f;
            if (comp is CompCauseGameCondition_TemperatureOffset adjuster)
            { kind = ClimateDeviceKinds.Shift; strength = adjuster.temperatureOffset; return true; }
            Type condition = comp.ConditionDef?.conditionClass;
            if (condition == null) return false;
            if (typeof(GameCondition_ColdSnap).IsAssignableFrom(condition)) { kind = ClimateDeviceKinds.Shift; strength = -20f; return true; }
            if (typeof(GameCondition_HeatWave).IsAssignableFrom(condition)) { kind = ClimateDeviceKinds.Shift; strength = 17f; return true; }
            if (typeof(GameCondition_SmokeSpewer).IsAssignableFrom(condition)) { kind = ClimateDeviceKinds.Shade; strength = SmokeSpewerTransmission; return true; }
            if (typeof(GameCondition_NoSunlight).IsAssignableFrom(condition)) { kind = ClimateDeviceKinds.Shade; strength = 0f; return true; }
            return false;
        }

        private struct DesiredDevice
        {
            public string DefName; public byte Kind; public int TileId, ThingId; public float RadiusTiles, Strength; public bool FromSite;
        }

        private static readonly Dictionary<string, DesiredDevice> desiredScratch = new Dictionary<string, DesiredDevice>();

        private void SyncClimateDevices(int gameTick)
        {
            if (gameTick % DeviceSyncIntervalTicks != 0 || scheduler?.ActiveEngineMode != GlobalClimateEngineMode.GpuAutodrive
                || scheduler.PublishedFrame == null || Find.WorldGrid?.Surface == null) return;
            int displayTick = GlobalClimateConstants.FrameStartTick(gameTick);
            CollectDesiredDevices();
            int effectiveTick = displayTick + DeviceLeadFrames * GlobalClimateConstants.TicksPerHour;
            bool truncated = false;
            foreach (var pair in desiredScratch)
            {
                DesiredDevice want = pair.Value;
                ClimateDeviceRecord record = devices.Find(r => r.Handle == pair.Key && r.RemovedFrameTick < 0);
                if (record != null && record.TileId == want.TileId && record.Kind == want.Kind
                    && Math.Abs(record.Strength - want.Strength) < 0.05f && record.RadiusTiles == want.RadiusTiles) continue;
                if (record == null)
                {
                    record = new ClimateDeviceRecord { Handle = pair.Key, RevealFrameTick = effectiveTick + GlobalClimateConstants.TicksPerHour };

                    record.Revealed = !(want.FromSite && hiddenDeviceThings.Contains(want.ThingId));
                    devices.Add(record);
                }
                record.DefName = want.DefName; record.Kind = want.Kind; record.TileId = want.TileId; record.ThingId = want.ThingId;
                record.RadiusTiles = want.RadiusTiles; record.Strength = want.Strength;
                if (!truncated) { truncated = true; TruncateForDevice(effectiveTick); }
                CellInputs.SetAutomatic(record.Handle, record.TileId, DeviceEffect(record), effectiveTick);
            }
            foreach (ClimateDeviceRecord record in devices)
            {
                if (record.RemovedFrameTick >= 0 || desiredScratch.ContainsKey(record.Handle)) continue;
                if (!truncated) { truncated = true; TruncateForDevice(effectiveTick); }
                CellInputs.RemoveAutomatic(record.Handle, effectiveTick);
                record.RemovedFrameTick = effectiveTick + GlobalClimateConstants.TicksPerHour;
                hiddenDeviceThings.Remove(record.ThingId);
            }

            devices.RemoveAll(r => r.RemovedFrameTick >= 0 && displayTick >= r.RemovedFrameTick);
            RevealDueDevices(displayTick, gameTick);
            RebuildHiddenSites();
        }

        private void CollectDesiredDevices()
        {
            desiredScratch.Clear();
            PlanetLayer surface = Find.WorldGrid.Surface;
            foreach (Site site in Find.WorldObjects.Sites)
            {
                if (site == null || !site.Tile.Valid || site.Tile.Layer != surface) continue;
                foreach (SitePart part in site.parts)
                    AddDesired(part.conditionCauser, site.Tile, true);
            }
            foreach (Map map in Find.Maps)
            {
                if (map == null || !map.Tile.Valid || map.Tile.Layer != surface) continue;
                foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.ConditionCauser))
                    AddDesired(thing, map.Tile, false);
                AddVents(map);
            }
        }

        private static void AddDesired(Thing thing, PlanetTile fallbackTile, bool fromSite)
        {
            if (thing == null || thing.Destroyed) return;
            var comp = thing.TryGetComp<CompCauseGameCondition>();
            if (comp == null || !comp.Active || !TryClassify(comp, out byte kind, out float strength)) return;
            PlanetTile tile = comp.MyTile.Valid ? comp.MyTile : fallbackTile;
            if (!tile.Valid || tile.Layer != Find.WorldGrid.Surface) return;
            if (kind == ClimateDeviceKinds.Shift && Math.Abs(strength) < 0.05f) return;
            string handle = DeviceHandlePrefix + thing.thingIDNumber;
            if (desiredScratch.ContainsKey(handle)) return;
            desiredScratch[handle] = new DesiredDevice
            {
                DefName = thing.def.defName, Kind = kind, TileId = tile.tileId, ThingId = thing.thingIDNumber,
                RadiusTiles = Math.Max(0, comp.Props.worldRange), Strength = strength, FromSite = fromSite
            };
        }

        private static void AddVents(Map map)
        {
            if (!ventDefsResolved)
            {
                heatVentDef = DefDatabase<ThingDef>.GetNamedSilentFail("AncientHeatVent");
                smokeVentDef = DefDatabase<ThingDef>.GetNamedSilentFail("AncientSmokeVent");
                ventDefsResolved = true;
            }
            AddVent(map, heatVentDef, ClimateDeviceKinds.Shift, 15f);
            AddVent(map, smokeVentDef, ClimateDeviceKinds.Shade, 0f);
        }

        private static void AddVent(Map map, ThingDef def, byte kind, float strength)
        {
            if (def == null) return;
            foreach (Thing thing in map.listerThings.ThingsOfDef(def))
            {
                if (!(thing.TryGetComp<CompAncientVent>() is CompAncientVent vent) || !vent.VentOn) continue;
                desiredScratch[DeviceHandlePrefix + "Vent." + def.defName + "." + map.uniqueID] = new DesiredDevice
                {
                    DefName = def.defName, Kind = kind, TileId = map.Tile.tileId, ThingId = thing.thingIDNumber,
                    RadiusTiles = 0f, Strength = strength, FromSite = false
                };
                return;
            }
        }

        private static GlobalAtmosphereCellEffect DeviceEffect(ClimateDeviceRecord record)
        {
            PlanetLayer surface = Find.WorldGrid.Surface;
            float radius = Math.Max(1e-6f, record.RadiusTiles * surface.AverageTileSize / surface.Radius);
            return record.Kind == ClimateDeviceKinds.Shade
                ? GlobalAtmosphereCellEffect.AreaShade(record.Strength, radius)
                : GlobalAtmosphereCellEffect.ClimateShift(Math.Sign(record.Strength) * DeviceKelvinPerHour, record.Strength, radius);
        }

        private void TruncateForDevice(int effectiveTick)
        {
            int dropped = scheduler.TruncateForecastAfter(effectiveTick);
            if (dropped > 0)
                Log.Message("[AtmosphereOverhaul] Climate device change: dropped " + dropped + " forecast frame(s) after tick " + effectiveTick
                    + " (12-hour rule); recomputing from there.");
        }

        private void RevealDueDevices(int displayTick, int gameTick)
        {
            foreach (ClimateDeviceRecord record in devices)
            {
                if (record.Revealed || displayTick < record.RevealFrameTick) continue;
                record.Revealed = true;
                hiddenDeviceThings.Remove(record.ThingId);
                Tutorial.AtmosphereLessons.Teach(Tutorial.AtmosphereLessonDefOf.AO_Lesson_ClimateMachines);
            }

            for (int i = deferredQuests.Count - 1; i >= 0; i--)
            {
                Quest quest = deferredQuests[i];
                bool waiting = quest != null && gameTick - deferredTicks[i] < DeferredLetterGiveUpTicks && QuestHasHiddenDevice(quest);
                if (waiting) continue;
                if (quest != null && (quest.State == QuestState.NotYetAccepted || quest.State == QuestState.Ongoing))
                {
                    quest.hiddenInUI = false;
                    foreach (int thing in QuestDeviceThings(quest)) hiddenDeviceThings.Remove(thing);
                    sendingDeferredLetter = true;
                    try { QuestUtility.SendLetterQuestAvailable(quest, deferredDiscovery[i].NullOrEmpty() ? null : deferredDiscovery[i]); }
                    finally { sendingDeferredLetter = false; }
                }
                deferredQuests.RemoveAt(i); deferredDiscovery.RemoveAt(i); deferredTicks.RemoveAt(i);
            }
        }

        private bool QuestHasHiddenDevice(Quest quest)
        {
            foreach (int thing in QuestDeviceThings(quest)) if (hiddenDeviceThings.Contains(thing)) return true;
            return false;
        }

        private static IEnumerable<int> QuestDeviceThings(Quest quest)
        {
            foreach (QuestPart part in quest.PartsListForReading)
                if (part is QuestPart_SpawnWorldObject spawn && spawn.worldObject is Site site)
                    foreach (SitePart sitePart in site.parts)
                        if (sitePart.conditionCauser != null) yield return sitePart.conditionCauser.thingIDNumber;
        }

        private void RebuildHiddenSites()
        {
            HiddenSiteIds.Clear();
            if (hiddenDeviceThings.Count == 0) return;
            foreach (Site site in Find.WorldObjects.Sites)
                foreach (SitePart part in site.parts)
                    if (part.conditionCauser != null && hiddenDeviceThings.Contains(part.conditionCauser.thingIDNumber)) HiddenSiteIds.Add(site.ID);
            foreach (Quest quest in deferredQuests)
                if (quest != null)
                    foreach (QuestPart part in quest.PartsListForReading)
                        if (part is QuestPart_SpawnWorldObject spawn && spawn.worldObject is Site site)
                            foreach (SitePart sitePart in site.parts)
                                if (sitePart.conditionCauser != null && hiddenDeviceThings.Contains(sitePart.conditionCauser.thingIDNumber)) HiddenSiteIds.Add(site.ID);
        }

        internal IEnumerable<ClimateDeviceRecord> VisibleDeviceSkies(int displayTick)
        {
            foreach (ClimateDeviceRecord record in devices)
            {
                if (record.Kind != ClimateDeviceKinds.Shade) continue;
                bool affecting = displayTick >= record.RevealFrameTick && (record.RemovedFrameTick < 0 || displayTick < record.RemovedFrameTick);
                if (Prefs.DevMode || (record.Revealed && affecting)) yield return record;
            }
        }

        private void ExposeClimateDevices()
        {
            List<int> hidden = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                hidden = new List<int>(hiddenDeviceThings);
                for (int i = deferredQuests.Count - 1; i >= 0; i--)
                    if (deferredQuests[i] == null) { deferredQuests.RemoveAt(i); deferredDiscovery.RemoveAt(i); deferredTicks.RemoveAt(i); }
            }
            Scribe_Collections.Look(ref devices, "aoClimateDevices", LookMode.Deep);
            Scribe_Collections.Look(ref hidden, "aoClimateDeviceHiddenThings", LookMode.Value);
            Scribe_Collections.Look(ref deferredQuests, "aoClimateDeviceDeferredQuests", LookMode.Reference);
            Scribe_Collections.Look(ref deferredDiscovery, "aoClimateDeviceDeferredDiscovery", LookMode.Value);
            Scribe_Collections.Look(ref deferredTicks, "aoClimateDeviceDeferredTicks", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.LoadingVars) hiddenDeviceThings = hidden != null ? new HashSet<int>(hidden) : new HashSet<int>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (devices == null) devices = new List<ClimateDeviceRecord>();
                if (hiddenDeviceThings == null) hiddenDeviceThings = new HashSet<int>();
                if (deferredQuests == null) deferredQuests = new List<Quest>();
                if (deferredDiscovery == null) deferredDiscovery = new List<string>();
                if (deferredTicks == null) deferredTicks = new List<int>();
                while (deferredDiscovery.Count < deferredQuests.Count) deferredDiscovery.Add(string.Empty);
                while (deferredTicks.Count < deferredQuests.Count) deferredTicks.Add(0);
                HiddenSiteIds.Clear();
            }
        }

        internal string DescribeClimateDevices()
        {
            if (devices.Count == 0) return "No climate devices.";
            var lines = new List<string>();
            foreach (ClimateDeviceRecord r in devices)
                lines.Add(r.DefName + " (" + r.Handle + "): " + (r.Kind == ClimateDeviceKinds.Shade ? "sky x" + r.Strength.ToString("0.##")
                    : (r.Strength >= 0 ? "+" : "") + r.Strength.ToString("0.#") + " K") + ", tile " + r.TileId + ", range " + r.RadiusTiles
                    + ", " + (r.Revealed ? "revealed" : "hidden") + ", affects from tick " + r.RevealFrameTick
                    + (r.RemovedFrameTick >= 0 ? ", removed (effect ends at tick " + r.RemovedFrameTick + ")" : ""));
            return string.Join("\n", lines);
        }
    }
}
