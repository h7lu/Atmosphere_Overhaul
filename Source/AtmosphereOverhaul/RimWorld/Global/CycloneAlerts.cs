using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation.Global;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
    [DefOf]
    public static class CycloneAlertDefOf
    {
        public static GameConditionDef AO_CycloneEye;

        static CycloneAlertDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(CycloneAlertDefOf));
        }
    }

        public class GameCondition_CycloneEye : GameCondition
    {
        public override float SkyGazeChanceFactor(Map map) => 8f;
        public override float SkyGazeJoyGainFactor(Map map) => 5f;
    }

        public class ThoughtWorker_CycloneEye : ThoughtWorker_GameCondition
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            return base.CurrentStateInternal(p).Active && p.SpawnedOrAnyParentSpawned && !p.PositionHeld.Roofed(p.MapHeld)
                && !PawnUtility.IsBiologicallyOrArtificiallyBlind(p);
        }
    }

        public sealed class CycloneAlerts : WorldComponent
    {
        private const int CheckTicks = 250;
        private const int ForecastHours = 23;
        private const float EyeStartWindMps = 20f, EyeKeepWindMps = 25f, EyeKeepMargin = 1.15f;
        private const float WindLeaveMargin = 1.2f, WindLeaveKm = 30f, ApproachResetFactor = 2f, ApproachResetKm = 200f;
        private const double EarthKm = 6371.0;
        private const int StageApproach = 1, StageWinds = 2;

        private Dictionary<long, int> stages = new Dictionary<long, int>();
        private readonly HashSet<int> presentStorms = new HashSet<int>();
        private readonly List<long> scratchKeys = new List<long>();

        public CycloneAlerts(World world) : base(world) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref stages, "cycloneAlertStages", LookMode.Value, LookMode.Value);
            if (stages == null) stages = new Dictionary<long, int>();
        }

        private static long Key(Map map, int stormId) => ((long)map.uniqueID << 32) | (uint)stormId;

        public override void WorldComponentTick()
        {
            if (Find.TickManager.TicksGame % CheckTicks != 0) return;
            GlobalAtmosphereWorldComponent world = GlobalAtmosphereWorldComponent.Current;
            GlobalForecastReader reader = world != null ? world.Reader : null;
            GlobalAtmosphereFrame frame = reader != null ? reader.PublishedFrame : null;
            GlobalWeatherSystems systems = frame != null ? frame.Weather : null;
            if (systems == null) return;

            presentStorms.Clear();
            for (int t = 0; t < systems.TrackCount; t++) presentStorms.Add(systems.TrackId[t]);
            scratchKeys.Clear();
            foreach (long key in stages.Keys)
                if (!presentStorms.Contains((int)(key & 0xFFFFFFFF))) scratchKeys.Add(key);
            for (int i = 0; i < scratchKeys.Count; i++) stages.Remove(scratchKeys[i]);

            foreach (Map map in Find.Maps)
            {
                if (!map.IsPlayerHome || !map.Tile.Valid || map.IsPocketMap || map.Biome == null || map.Biome.inVacuum) continue;
                CheckMap(map, reader, frame, systems);
            }
        }

        private void CheckMap(Map map, GlobalForecastReader reader, GlobalAtmosphereFrame frame, GlobalWeatherSystems systems)
        {
            Vector2 longLat = Find.WorldGrid.LongLatOf(map.Tile);
            double lat = longLat.y * Mathf.Deg2Rad, lon = longLat.x * Mathf.Deg2Rad;
            GameCondition eye = map.gameConditionManager.GetActiveCondition(CycloneAlertDefOf.AO_CycloneEye);
            double eyeRatio = double.MaxValue;
            int eyeCategory = 0;

            for (int t = 0; t < systems.TrackCount; t++)
            {
                int last = systems.TrackStart[t + 1] - 1;
                if (last < systems.TrackStart[t]) continue;
                int id = systems.TrackId[t];
                double km = DistanceKm(lat, lon, systems.TrackLatitudeRadians[last], systems.TrackLongitudeRadians[last]);
                float windKm = t < systems.TrackWindKm.Length ? systems.TrackWindKm[t] : 0f;
                float eyeKm = t < systems.TrackEyeKm.Length ? systems.TrackEyeKm[t] : 0f;
                int category = Math.Max(1, (int)systems.TrackCategory[last]);
                long key = Key(map, id);
                stages.TryGetValue(key, out int stage);

                if (windKm > 0f && km < windKm)
                {
                    if (stage < StageWinds)
                    {
                        Send(map, "AO_CycloneWindsLabel", "AO_CycloneWindsText", LetterDefOf.ThreatSmall, category, 0);
                        stages[key] = StageWinds;
                    }
                }
                else
                {
                    if (stage == StageWinds)
                    {
                        if (km <= windKm * WindLeaveMargin + WindLeaveKm) {  }
                        else { stages.Remove(key); stage = 0; }
                    }
                    if (stage != StageWinds)
                    {
                        int hours = HoursUntilWinds(map, reader, frame, id, lat, lon);
                        if (hours >= 0 && stage == 0)
                        {
                            Send(map, "AO_CycloneApproachLabel", "AO_CycloneApproachText", LetterDefOf.NegativeEvent, category, Math.Max(1, hours));
                            stages[key] = StageApproach;
                        }
                        else if (hours < 0 && stage == StageApproach && km > windKm * ApproachResetFactor + ApproachResetKm)
                            stages.Remove(key);
                    }
                }

                if (eyeKm > 1f && km / eyeKm < eyeRatio) { eyeRatio = km / eyeKm; eyeCategory = category; }
            }

            UpdateEye(map, eye, eyeRatio, eyeCategory);
        }

        private void UpdateEye(Map map, GameCondition eye, double eyeRatio, int category)
        {
            if (CycloneAlertDefOf.AO_CycloneEye == null) return;
            bool windKnown = AtmosphereInterface.TryGetAmbientWind(map, out Vector2 ambient);
            float wind = windKnown ? ambient.magnitude : float.MaxValue;
            if (eye == null)
            {
                if (windKnown && eyeRatio < 1.0 && wind < EyeStartWindMps)
                {
                    GameCondition made = GameConditionMaker.MakeCondition(CycloneAlertDefOf.AO_CycloneEye, GenDate.TicksPerHour);
                    map.gameConditionManager.RegisterCondition(made);
                    Send(map, "AO_CycloneEyeLabel", "AO_CycloneEyeText", LetterDefOf.PositiveEvent, category, 0);
                }
            }
            else if (windKnown && eyeRatio < EyeKeepMargin && wind < EyeKeepWindMps)
                eye.TicksLeft = Math.Max(eye.TicksLeft, GenDate.TicksPerHour / 2);
            else
                eye.End();
        }

                private static int HoursUntilWinds(Map map, GlobalForecastReader reader, GlobalAtmosphereFrame published, int stormId, double lat, double lon)
        {
            for (int h = 1; h <= ForecastHours; h++)
            {
                if (!reader.TryGetFrameForTick(published.FrameTick + h * GlobalClimateConstants.TicksPerHour, out GlobalAtmosphereFrame future)) break;
                GlobalWeatherSystems systems = future.Weather;
                if (systems == null) continue;
                for (int t = 0; t < systems.TrackCount; t++)
                {
                    if (systems.TrackId[t] != stormId) continue;
                    int last = systems.TrackStart[t + 1] - 1;
                    if (last < systems.TrackStart[t] || t >= systems.TrackWindKm.Length) break;
                    float windKm = systems.TrackWindKm[t];
                    if (windKm > 0f && DistanceKm(lat, lon, systems.TrackLatitudeRadians[last], systems.TrackLongitudeRadians[last]) < windKm) return h;
                    break;
                }
            }
            return -1;
        }

        private static void Send(Map map, string labelKey, string textKey, LetterDef letter, int category, int hours)
        {
            string name = map.Parent != null ? map.Parent.LabelCap : map.Tile.ToString();
            Find.LetterStack.ReceiveLetter(labelKey.Translate(), textKey.Translate(name, category, hours), letter, new TargetInfo(map.Center, map));
        }

                private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            double dLat = lat2 - lat1, dLon = lon2 - lon1;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * EarthKm * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
        }
    }
}
