using System.Collections.Generic;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Tutorial
{
        [DefOf]
    public static class AtmosphereLessonDefOf
    {
        public static ConceptDef AO_Lesson_Wind;
        public static ConceptDef AO_Lesson_DangerousWind;
        public static ConceptDef AO_Lesson_WindDamage;
        public static ConceptDef AO_Lesson_Tornadoes;
        public static ConceptDef AO_Lesson_RoomAir;
        public static ConceptDef AO_Lesson_HeatersCoolersFans;
        public static ConceptDef AO_Lesson_HumidityDevices;
        public static ConceptDef AO_Lesson_Mist;
        public static ConceptDef AO_Lesson_AirPressure;
        public static ConceptDef AO_Lesson_PressureOnWalls;
        public static ConceptDef AO_Lesson_AirVents;
        public static ConceptDef AO_Lesson_StaleAir;
        public static ConceptDef AO_Lesson_FireOxygen;
        public static ConceptDef AO_Lesson_AtmosphereHealth;
        public static ConceptDef AO_Lesson_PressureAdaptation;
        public static ConceptDef AO_Lesson_BlastWaves;
        public static ConceptDef AO_Lesson_BreathingGear;
        public static ConceptDef AO_Lesson_RefillBreathingGear;
        public static ConceptDef AO_Lesson_GasTanks;
        public static ConceptDef AO_Lesson_CaravanWater;
        public static ConceptDef AO_Lesson_SoilWater;
        public static ConceptDef AO_Lesson_Watering;
        public static ConceptDef AO_Lesson_PlantsAir;
        public static ConceptDef AO_Lesson_WindTurbinesSteam;
        public static ConceptDef AO_Lesson_Turbojets;
        public static ConceptDef AO_Lesson_Vacuum;
        public static ConceptDef AO_Lesson_HullPressure;
        public static ConceptDef AO_Lesson_PlanetWeather;
        public static ConceptDef AO_Lesson_WaitingForWeather;
        public static ConceptDef AO_Lesson_WeatherRadar;
        public static ConceptDef AO_Lesson_WeatherSystems;
        public static ConceptDef AO_Lesson_TropicalCyclones;
        public static ConceptDef AO_Lesson_SeaIce;
        public static ConceptDef AO_Lesson_DustSmogAsh;
        public static ConceptDef AO_Lesson_ClimateMachines;

        static AtmosphereLessonDefOf() { DefOfHelper.EnsureInitializedInCtor(typeof(AtmosphereLessonDefOf)); }
    }

    public static class AtmosphereLessons
    {
                public static void Teach(ConceptDef lesson, OpportunityType type = OpportunityType.Important)
        {
            if (lesson == null || Current.Game == null || PlayerKnowledgeDatabase.IsComplete(lesson)) return;
            LessonAutoActivator.TeachOpportunity(lesson, type);
        }

                public static void Teach(ConceptDef lesson, Map map, OpportunityType type = OpportunityType.Important)
        {
            if (map != null && IsPlayerMap(map)) Teach(lesson, type);
        }

        public static bool Known(ConceptDef lesson) => lesson == null || PlayerKnowledgeDatabase.IsComplete(lesson);

        public static bool IsPlayerMap(Map map) => map.IsPlayerHome || map.mapPawns.FreeColonistsSpawnedCount > 0;
    }

        public sealed class AtmosphereLessonsGameComponent : GameComponent
    {
        private const int CheckTicks = 250;
        private const float ModerateWindMps = 8f;
        private const float RoomPressureDifferencePa = 3000f;
        private const int StaleOxygenPercent = 17;
        private const float AdaptationChangeHpa = 150f;
        private const float LowBreathingSupply = 0.25f;
        private const double TornadoNearKm = 400, CycloneNearKm = 800;

        private static readonly string[] HeaterCoolerFanDefs =
            { "Heater", "Cooler", "PassiveCooler", "AO_HouseholdFan", "AO_WindUpFan", "AO_IndustrialBlower", "AO_ArchotechWindProducer" };
        private static readonly string[] HumidityDeviceDefs = { "AO_Humidifier", "AO_Dehumidifier" };
        private static readonly string[] TurbineSteamDefs = { "WindTurbine", "GeothermalGenerator" };
        private static readonly string[] AtmosphereHediffDefs =
            { "AO_Hypoxia", "AO_OxygenToxicity", "AO_Ebullism", "AO_HighPressureSickness", "AO_DecompressionSickness", "AO_Barotrauma" };

        private List<ThingDef> heaterCoolerFans, humidityDevices, turbinesSteam, vents;
        private List<HediffDef> atmosphereHediffs;
        private ThingDef turbojet, compressor, radar, blight;

        public AtmosphereLessonsGameComponent(Game game) { }

        public override void GameComponentUpdate()
        {
            if (Current.ProgramState != ProgramState.Playing || !WorldRendererUtility.WorldSelected) return;
            AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_PlanetWeather);
            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_SeaIce))
            {
                PlanetTile selected = Find.WorldSelector.SelectedTile;
                if (selected.Valid && IsSeaIce(selected)) AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_SeaIce);
            }
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % CheckTicks != 0 || !TutorSystem.AdaptiveTrainingEnabled) return;
            if (heaterCoolerFans == null) ResolveDefs();
            foreach (Map map in Find.Maps)
                if (AtmosphereLessons.IsPlayerMap(map)) CheckMap(map);
            CheckResearch();
            CheckWorld();
        }

        private void ResolveDefs()
        {
            heaterCoolerFans = Things(HeaterCoolerFanDefs);
            humidityDevices = Things(HumidityDeviceDefs);
            turbinesSteam = Things(TurbineSteamDefs);
            vents = new List<ThingDef>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
                if (def.thingClass != null && typeof(Building_Vent).IsAssignableFrom(def.thingClass)) vents.Add(def);
            atmosphereHediffs = new List<HediffDef>();
            foreach (string name in AtmosphereHediffDefs)
            {
                HediffDef def = DefDatabase<HediffDef>.GetNamedSilentFail(name);
                if (def != null) atmosphereHediffs.Add(def);
            }
            turbojet = DefDatabase<ThingDef>.GetNamedSilentFail("AO_Turbojet");
            compressor = DefDatabase<ThingDef>.GetNamedSilentFail("AO_AirCompressor");
            radar = DefDatabase<ThingDef>.GetNamedSilentFail("AO_DopplerWeatherRadar");
            blight = DefDatabase<ThingDef>.GetNamedSilentFail("Blight");
        }

        private static List<ThingDef> Things(string[] names)
        {
            var list = new List<ThingDef>();
            foreach (string name in names)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (def != null) list.Add(def);
            }
            return list;
        }

        private static bool Has(Map map, List<ThingDef> defs)
        {
            foreach (ThingDef def in defs)
                if (map.listerBuildings.ColonistsHaveBuilding(def)) return true;
            return false;
        }

        private void CheckMap(Map map)
        {
            bool vacuum = VacuumEnvironment.IsVacuumMap(map);
            if (vacuum) AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_Vacuum, OpportunityType.Critical);

            if (!vacuum && !AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_Wind)
                && AtmosphereInterface.TryGetAmbientWind(map, out Vector2 ambient) && ambient.magnitude > ModerateWindMps)
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_Wind, OpportunityType.GoodToKnow);

            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_HeatersCoolersFans) && Has(map, heaterCoolerFans))
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_HeatersCoolersFans, OpportunityType.GoodToKnow);
            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_HumidityDevices) && Has(map, humidityDevices))
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_HumidityDevices, OpportunityType.GoodToKnow);
            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_AirVents) && Has(map, vents))
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_AirVents, OpportunityType.GoodToKnow);
            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_WindTurbinesSteam) && Has(map, turbinesSteam))
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_WindTurbinesSteam, OpportunityType.GoodToKnow);
            if (turbojet != null && !AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_Turbojets)
                && map.listerBuildings.ColonistsHaveBuilding(turbojet))
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_Turbojets);

            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_FireOxygen) && map.listerThings.ThingsOfDef(ThingDefOf.Fire).Count > 0)
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_FireOxygen);
            if (!AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_Mist))
            {
                WeatherDef weather = map.weatherManager?.curWeather;
                if (weather != null && weather.defName.Contains("Fog")) AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_Mist, OpportunityType.GoodToKnow);
            }

            bool soilKnown = AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_SoilWater) && AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_Watering);
            bool plantsKnown = AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_PlantsAir);
            if (!soilKnown || !plantsKnown)
                foreach (Zone zone in map.zoneManager.AllZones)
                {
                    if (!(zone is Zone_Growing) || zone.cells.Count == 0) continue;
                    AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_SoilWater, OpportunityType.GoodToKnow);
                    AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_Watering, OpportunityType.GoodToKnow);
                    if (!plantsKnown && Enclosed(zone.cells[0].GetRoom(map)))
                    { AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_PlantsAir, OpportunityType.GoodToKnow); plantsKnown = true; }
                }
            if (!plantsKnown && blight != null && map.listerThings.ThingsOfDef(blight).Count > 0)
                AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_PlantsAir);

            CheckRooms(map, vacuum);
            CheckColonists(map, vacuum);
        }

        private static bool Enclosed(Room room) => room != null && !room.PsychologicallyOutdoors && room.OpenRoofCount == 0 && !room.TouchesMapEdge;

        private static void CheckRooms(Map map, bool vacuum)
        {
            bool roomKnown = AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_RoomAir);
            bool pressureKnown = AtmosphereLessons.Known(AtmosphereLessonDefOf.AO_Lesson_AirPressure);
            if (roomKnown && pressureKnown) return;
            AtmosphereMapComponent component = map.GetComponent<AtmosphereMapComponent>();
            IReadOnlyList<Room> rooms = map.regionGrid.AllRooms;
            for (int i = 0; i < rooms.Count && !(roomKnown && pressureKnown); i++)
            {
                Room room = rooms[i];
                if (!Enclosed(room) || room.CellCount < 4 || !BuiltByPlayer(room, map)) continue;
                if (!roomKnown) { AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_RoomAir, OpportunityType.GoodToKnow); roomKnown = true; }
                if (!pressureKnown && component != null)
                {
                    foreach (IntVec3 cell in room.Cells)
                    {
                        if (component.TryGetStaticPressurePascals(cell, out float pascals)
                            && Mathf.Abs(pascals - component.AmbientSurfacePressurePa) > RoomPressureDifferencePa)
                        { AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_AirPressure); pressureKnown = true; }
                        break;
                    }
                }
            }
        }

        private static bool BuiltByPlayer(Room room, Map map)
        {
            foreach (IntVec3 cell in room.BorderCells)
            {
                if (!cell.InBounds(map)) continue;
                Building edifice = cell.GetEdifice(map);
                if (edifice != null && edifice.Faction == Faction.OfPlayer) return true;
            }
            return false;
        }

        private void CheckColonists(Map map, bool vacuum)
        {
            ConceptDef stale = AtmosphereLessonDefOf.AO_Lesson_StaleAir, health = AtmosphereLessonDefOf.AO_Lesson_AtmosphereHealth;
            ConceptDef adaptation = AtmosphereLessonDefOf.AO_Lesson_PressureAdaptation;
            ConceptDef gear = AtmosphereLessonDefOf.AO_Lesson_BreathingGear, refill = AtmosphereLessonDefOf.AO_Lesson_RefillBreathingGear;
            ConceptDef mist = AtmosphereLessonDefOf.AO_Lesson_Mist;
            if (AtmosphereLessons.Known(stale) && AtmosphereLessons.Known(health) && AtmosphereLessons.Known(adaptation)
                && AtmosphereLessons.Known(gear) && AtmosphereLessons.Known(refill) && AtmosphereLessons.Known(mist)) return;
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
            {
                IntVec3 cell = pawn.Position;
                if (!vacuum && !AtmosphereLessons.Known(stale) && AtmosphereInterface.TryGetOxygenPercent(map, cell, out byte oxygen)
                    && oxygen < StaleOxygenPercent)
                    AtmosphereLessons.Teach(stale, OpportunityType.Critical);
                if (!AtmosphereLessons.Known(mist) && AtmosphereInterface.TryGetMist(map, cell, out float density)
                    && density > Simulation.LocalAtmosphereSettings.DefaultMistRenderZeroDensity)
                    AtmosphereLessons.Teach(mist, OpportunityType.GoodToKnow);
                if (!AtmosphereLessons.Known(health) && pawn.health?.hediffSet != null)
                    foreach (HediffDef def in atmosphereHediffs)
                        if (pawn.health.hediffSet.HasHediff(def)) { AtmosphereLessons.Teach(health, OpportunityType.Critical); break; }
                if (!AtmosphereLessons.Known(adaptation))
                {
                    float adapted = PawnAtmosphere.AdaptedPressureHpa(pawn);
                    if (adapted >= 0f && Mathf.Abs(adapted - 1013.25f) > AdaptationChangeHpa)
                        AtmosphereLessons.Teach(adaptation, OpportunityType.GoodToKnow);
                }
                if ((!AtmosphereLessons.Known(gear) || !AtmosphereLessons.Known(refill)) && pawn.apparel != null)
                    foreach (Apparel apparel in pawn.apparel.WornApparel)
                    {
                        CompBreathingSupply supply = apparel.TryGetComp<CompBreathingSupply>();
                        if (supply == null) continue;
                        AtmosphereLessons.Teach(gear, OpportunityType.GoodToKnow);
                        if (supply.Fraction < LowBreathingSupply) AtmosphereLessons.Teach(refill);
                    }
            }
        }

        private void CheckResearch()
        {
            ConceptDef humidity = AtmosphereLessonDefOf.AO_Lesson_HumidityDevices;
            if (!AtmosphereLessons.Known(humidity))
                foreach (ThingDef def in humidityDevices)
                    if (def.IsResearchFinished) { AtmosphereLessons.Teach(humidity, OpportunityType.GoodToKnow); break; }
            if (compressor != null && compressor.IsResearchFinished) AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_GasTanks, OpportunityType.GoodToKnow);
            if (radar != null && radar.IsResearchFinished) AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_WeatherRadar, OpportunityType.GoodToKnow);
        }

        private static void CheckWorld()
        {
            ConceptDef tornado = AtmosphereLessonDefOf.AO_Lesson_Tornadoes, cyclone = AtmosphereLessonDefOf.AO_Lesson_TropicalCyclones;
            if (!AtmosphereLessons.Known(tornado) || !AtmosphereLessons.Known(cyclone))
            {
                GlobalWeatherSystems systems = GlobalAtmosphereWorldComponent.Current?.Reader?.PublishedFrame?.Weather;
                if (systems != null && Find.WorldGrid != null)
                    foreach (Map map in Find.Maps)
                    {
                        if (!map.IsPlayerHome || !map.Tile.Valid) continue;
                        Vector2 longLat = Find.WorldGrid.LongLatOf(map.Tile);
                        double lat = longLat.y * Mathf.Deg2Rad, lon = longLat.x * Mathf.Deg2Rad;
                        for (int i = 0; i < systems.MarkerCount; i++)
                        {
                            byte kind = systems.MarkerKind[i];
                            double km = DistanceKm(lat, lon, systems.MarkerLatitudeRadians[i], systems.MarkerLongitudeRadians[i]);
                            if (kind == GlobalWeatherSystems.MarkerTornado && km < TornadoNearKm) AtmosphereLessons.Teach(tornado);
                            else if (kind >= 1 && kind <= 5 && km < CycloneNearKm) AtmosphereLessons.Teach(cyclone, OpportunityType.Critical);
                        }
                    }
            }
            ConceptDef seaIce = AtmosphereLessonDefOf.AO_Lesson_SeaIce;
            if (AtmosphereLessons.Known(seaIce) || Find.WorldObjects == null) return;
            foreach (Settlement settlement in Find.WorldObjects.SettlementBases)
                if (settlement.Faction == Faction.OfPlayer && IsSeaIce(settlement.Tile)) { AtmosphereLessons.Teach(seaIce); return; }
            foreach (Caravan caravan in Find.WorldObjects.Caravans)
                if (caravan.Faction == Faction.OfPlayer && IsSeaIce(caravan.Tile)) { AtmosphereLessons.Teach(seaIce); return; }
        }

        private static bool IsSeaIce(PlanetTile tile)
        {
            Tile data = tile.Valid ? Find.WorldGrid[tile] : null;
            return data?.PrimaryBiome != null && (data.PrimaryBiome == BiomeDefOf.SeaIce || data.PrimaryBiome.defName == "SeaIce");
        }

        private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            double c = System.Math.Sin(lat1) * System.Math.Sin(lat2) + System.Math.Cos(lat1) * System.Math.Cos(lat2) * System.Math.Cos(lon2 - lon1);
            return System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, c))) * 6371.0;
        }
    }

        [HarmonyPatch(typeof(Dialog_FormCaravan), nameof(Dialog_FormCaravan.PostOpen))]
    internal static class Dialog_FormCaravan_PostOpen_LessonPatch
    {
        public static void Postfix() => AtmosphereLessons.Teach(AtmosphereLessonDefOf.AO_Lesson_CaravanWater);
    }
}
