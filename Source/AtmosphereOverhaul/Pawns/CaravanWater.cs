using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Pawns
{
        public static class CaravanWater
    {

        private static readonly HashSet<string> RiverMutators = new HashSet<string>
        {
            "Headwater", "RiverDelta", "RiverConfluence", "RiverIsland", "River",
            "Lake", "LakeWithIsland", "LakeWithIslands", "Lakeshore", "Pond", "CaveLakes"
        };

        private static readonly HashSet<int> notifiedOutOfWater = new HashSet<int>();

        private static int cachedTileId = -1;
        private static int cachedHour = -1;
        private static float cachedCoverage;

        public const float RainForageMmPerHour = 0.3f;

        public static float ForageCoverage(PlanetTile tile)
        {
            if (!tile.Valid) return 0f;
            int hour = Find.TickManager.TicksAbs / GenDate.TicksPerHour;
            if (tile.tileId == cachedTileId && hour == cachedHour) return cachedCoverage;
            cachedTileId = tile.tileId;
            cachedHour = hour;
            cachedCoverage = ComputeCoverage(tile, out _);
            return cachedCoverage;
        }

        public static float ComputeCoverage(PlanetTile tile, out string reasonKey)
        {
            reasonKey = "AO_WaterForage_Dry";
            Tile info = Find.WorldGrid[tile];
            if (info == null) return 0f;
            if (HasFreshWater(info))
            {
                reasonKey = "AO_WaterForage_River";
                return 1f;
            }
            if (GlobalAtmosphereInterface.TryGetSample(tile, out GlobalAtmosphereSample sample)
                && GlobalPrecipitationUtility.MillimetersPerHour(sample.PrecipitationChance01) >= RainForageMmPerHour)
            {
                reasonKey = "AO_WaterForage_Rain";
                return 1f;
            }
            return 0.5f * Mathf.Clamp01(info.rainfall / 2500f);
        }

                public static float LastingCoverage(PlanetTile tile)
        {
            Tile info = tile.Valid ? Find.WorldGrid[tile] : null;
            if (info == null) return 0f;
            return HasFreshWater(info) ? 1f : 0.5f * Mathf.Clamp01(info.rainfall / 2500f);
        }

        private static bool HasFreshWater(Tile info)
        {
            if (info is SurfaceTile surface && surface.Rivers != null && surface.Rivers.Count > 0) return true;
            IList<TileMutatorDef> mutators = info.Mutators;
            if (mutators != null)
                for (int i = 0; i < mutators.Count; i++)
                    if (mutators[i] != null && RiverMutators.Contains(mutators[i].defName)) return true;
            return false;
        }

                public static void TryDrink(Caravan caravan, Pawn pawn, Need_Hydration need)
        {
            if (need.CurLevelPercentage >= need.PercentageWantDrink) return;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) return;
            List<Thing> items = CaravanInventoryUtility.AllInventoryItems(caravan);
            Thing stack = null;
            for (int i = 0; i < items.Count; i++)
                if (items[i].def == water) { stack = items[i]; break; }
            if (stack == null)
            {
                if (need.Dehydrated && notifiedOutOfWater.Add(caravan.ID))
                    Messages.Message("AO_MessageCaravanOutOfWater".Translate(caravan.LabelCap), caravan, MessageTypeDefOf.ThreatBig);
                return;
            }
            notifiedOutOfWater.Remove(caravan.ID);
            Pawn owner = CaravanInventoryUtility.GetOwnerOf(caravan, stack);
            int units = HydrationUtility.UnitsWanted(need, stack.stackCount);
            if (units < 1) return;
            if (units >= stack.stackCount)
            {
                owner?.inventory.innerContainer.Remove(stack);
                stack.Destroy();
            }
            else
            {
                stack.SplitOff(units).Destroy();
            }
            caravan.RecacheInventory();
            need.AddWater(units * HydrationUtility.LevelPerWaterUnit);
        }

                public sealed class Route
        {
            public readonly List<PlanetTile> Tiles = new List<PlanetTile>();
            public readonly List<int> Ticks = new List<int>();
            public readonly List<float> Cover = new List<float>();
            public readonly List<float> Humidity = new List<float>();
            public bool HasDestination;
            public int TicksToArrive => Ticks.Count > 0 ? Ticks[Ticks.Count - 1] : 0;
        }

        private static readonly List<(PlanetTile tile, int ticks)> tmpTimeline = new List<(PlanetTile tile, int ticks)>();

        public static Route BuildRoute(PlanetTile from, PlanetTile to, WorldPath path, float nextTileCostLeft, int ticksPerMove)
        {
            var route = new Route();
            tmpTimeline.Clear();
            if (to.Valid && to != from && path != null && path.Found)
            {
                CaravanArrivalTimeEstimator.EstimatedTicksToArriveToEvery(from, to, path, nextTileCostLeft, ticksPerMove,
                    Find.TickManager.TicksAbs, tmpTimeline);
                route.HasDestination = true;
            }
            else tmpTimeline.Add((from, 0));
            for (int i = 0; i < tmpTimeline.Count; i++)
            {
                PlanetTile tile = tmpTimeline[i].tile;
                route.Tiles.Add(tile);
                route.Ticks.Add(tmpTimeline[i].ticks);
                route.Cover.Add(tile == from ? ComputeCoverage(tile, out _) : LastingCoverage(tile));
                route.Humidity.Add(GlobalAtmosphereInterface.TryGetSample(tile, out GlobalAtmosphereSample sample)
                    ? HydrationUtility.HumidityFactor(Mathf.Clamp01(sample.LowerHumidity01), sample.LowerTemperatureCelsius)
                    : HydrationUtility.HumidityFactor(0.5f, 20f));
            }
            tmpTimeline.Clear();
            return route;
        }

                public static float NeedPerDay(IEnumerable<Pawn> pawns)
        {
            float perDay = 0f;
            foreach (Pawn p in pawns)
                if (HydrationUtility.NeedOf(p) != null) perDay += HydrationUtility.BaseFallPerTick(p) * GenDate.TicksPerDay;
            return perDay;
        }

                public static float DaysOfWater(Route route, float needPerDay, int units, out float foragedUnitsPerDay)
        {
            foragedUnitsPerDay = 0f;
            int n = route.Tiles.Count;
            if (n == 0 || needPerDay <= 1e-6f) return float.PositiveInfinity;
            float left = units * HydrationUtility.LevelPerWaterUnit;
            float days = -1f, foraged = 0f, total = 0f;
            for (int i = 0; i < n - 1; i++)
            {
                float dt = (route.Ticks[i + 1] - route.Ticks[i]) / (float)GenDate.TicksPerDay;
                if (dt <= 0f) continue;
                float need = needPerDay * route.Humidity[i];
                float rate = need * (1f - route.Cover[i]);
                foraged += need * route.Cover[i] * dt;
                total += dt;
                if (days >= 0f) continue;
                if (rate > 0f && rate * dt >= left) days = route.Ticks[i] / (float)GenDate.TicksPerDay + left / rate;
                else left -= rate * dt;
            }
            float lastNeed = needPerDay * route.Humidity[n - 1];
            float lastRate = lastNeed * (1f - route.Cover[n - 1]);
            if (days < 0f)
                days = lastRate <= 1e-6f ? float.PositiveInfinity : route.Ticks[n - 1] / (float)GenDate.TicksPerDay + left / lastRate;
            foragedUnitsPerDay = (total > 0f ? foraged / total : lastNeed * route.Cover[n - 1]) / HydrationUtility.LevelPerWaterUnit;
            return days;
        }

                public static bool LandCoversAll(Route route)
        {
            for (int i = 0; i < route.Cover.Count; i++) if (route.Cover[i] < 0.999f) return false;
            return route.Cover.Count > 0;
        }

        public static int CountUnits(IEnumerable<Thing> things)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            int n = 0;
            foreach (Thing t in things)
                if (t.def == water) n += t.stackCount;
            return n;
        }

        public static bool Abundant(float days) => float.IsInfinity(days) || days >= 600f;

        public static string DaysLabel(float days)
        {
            return Abundant(days) ? "AO_WaterDaysInfinite".Translate().Resolve() : days.ToString("0.#");
        }

        public static readonly Color AbundantColor = new Color(0.45f, 0.72f, 1f);
        private static readonly List<Pair<float, Color>> DaysColorNoRoute = new List<Pair<float, Color>>
        {
            new Pair<float, Color>(1f, Color.red),
            new Pair<float, Color>(2f, Color.white)
        };
        private static readonly List<Pair<float, Color>> DaysColorKnownRoute = new List<Pair<float, Color>>
        {
            new Pair<float, Color>(0.3f, ColorLibrary.RedReadable),
            new Pair<float, Color>(0.9f, Color.yellow),
            new Pair<float, Color>(1.02f, Color.green)
        };

        public static Color DaysColor(float days, Route route)
        {
            if (Abundant(days)) return AbundantColor;
            if (route != null && route.HasDestination && route.TicksToArrive > 0)
                return GenUI.LerpColor(DaysColorKnownRoute, days / (route.TicksToArrive / (float)GenDate.TicksPerDay));
            return GenUI.LerpColor(DaysColorNoRoute, days);
        }

        public static string DaysTip(PlanetTile tile, Route route)
        {
            float coverage = ComputeCoverage(tile, out string key);
            string tip = "AO_WaterDaysTip".Translate().Resolve();
            if (route != null && route.HasDestination) tip += "\n" + "AO_WaterDaysTipRoute".Translate().Resolve();
            return tip + "\n\n" + key.Translate(coverage.ToStringPercent("F0")).Resolve();
        }

                public static Route RouteOf(Caravan caravan)
        {
            Caravan_PathFollower pather = caravan.pather;
            if (pather != null && pather.Moving && pather.curPath != null && pather.curPath.Found)
                return BuildRoute(caravan.Tile, pather.Destination, pather.curPath, pather.nextTileCostLeft, caravan.TicksPerMove);
            return BuildRoute(caravan.Tile, PlanetTile.Invalid, null, 0f, 0);
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using AtmosphereOverhaul.Pawns;

        [HarmonyPatch(typeof(Caravan), nameof(Caravan.GetInspectString))]
    internal static class Caravan_GetInspectString_WaterPatch
    {
        private const int RecacheTicks = 250;
        private static readonly Dictionary<int, (int tick, CaravanWater.Route route)> routes = new Dictionary<int, (int, CaravanWater.Route)>();

        private static readonly List<int> staleIds = new List<int>();

        private static void Prune(int now)
        {
            staleIds.Clear();
            foreach (KeyValuePair<int, (int tick, CaravanWater.Route route)> kv in routes) if (now - kv.Value.tick > 60000) staleIds.Add(kv.Key);
            for (int i = 0; i < staleIds.Count; i++) routes.Remove(staleIds[i]);
            staleIds.Clear();
        }

        public static void Postfix(Caravan __instance, ref string __result)
        {
            if (!HydrationUtility.Enabled || __instance.IsPlayerControlled == false) return;
            List<Pawn> pawns = __instance.PawnsListForReading;
            float needPerDay = CaravanWater.NeedPerDay(pawns);
            if (needPerDay <= 0f) return;
            int now = Find.TickManager.TicksGame;
            if (!routes.TryGetValue(__instance.ID, out var cached) || now - cached.tick >= RecacheTicks)
            {
                cached = (now, CaravanWater.RouteOf(__instance));
                routes[__instance.ID] = cached;
                if (routes.Count > 64) Prune(now);
            }
            int units = CaravanWater.CountUnits(CaravanInventoryUtility.AllInventoryItems(__instance));
            float days = CaravanWater.DaysOfWater(cached.route, needPerDay, units, out _);
            float coverage = CaravanWater.ForageCoverage(__instance.Tile);
            __result += "\n" + "AO_CaravanWaterInspect".Translate(CaravanWater.DaysLabel(days), units, coverage.ToStringPercent("F0")).Resolve();
        }
    }

        [HarmonyPatch(typeof(Dialog_FormCaravan), nameof(Dialog_FormCaravan.DoWindowContents))]
    internal static class Dialog_FormCaravan_WaterPatch
    {
        [System.ThreadStatic] public static Dialog_FormCaravan Current;

        public static void Prefix(Dialog_FormCaravan __instance) { Current = __instance; }
        public static void Finalizer() { Current = null; }
    }

    [HarmonyPatch(typeof(TransferableUIUtility), nameof(TransferableUIUtility.DrawExtraInfo))]
    internal static class TransferableUIUtility_DrawExtraInfo_WaterPatch
    {
        private static readonly AccessTools.FieldRef<List<TransferableUIUtility.ExtraInfo>> CaravanInfoList =
            AccessTools.StaticFieldRefAccess<List<TransferableUIUtility.ExtraInfo>>(AccessTools.Field(typeof(CaravanUIUtility), "tmpInfo"));
        private static readonly AccessTools.FieldRef<Dialog_FormCaravan, PlanetTile> DestinationTile =
            AccessTools.FieldRefAccess<Dialog_FormCaravan, PlanetTile>("destinationTile");

        private const int RecacheFrames = 30;
        private static readonly List<Pawn> tmpPawns = new List<Pawn>();
        private static Dialog_FormCaravan routeDialog;
        private static PlanetTile routeFrom = PlanetTile.Invalid, routeTo = PlanetTile.Invalid;
        private static int routeTicksPerMove, routeFrame = -9999;
        private static CaravanWater.Route route;

        public static void Prefix(List<TransferableUIUtility.ExtraInfo> info)
        {
            Dialog_FormCaravan dialog = Dialog_FormCaravan_WaterPatch.Current;
            if (dialog == null || !HydrationUtility.Enabled || info == null || info != CaravanInfoList()) return;
            tmpPawns.Clear();
            int units = 0;
            ThingDef water = AO_WaterDefOf.AO_Water;
            List<TransferableOneWay> trs = dialog.transferables;
            for (int i = 0; i < trs.Count; i++)
            {
                TransferableOneWay tr = trs[i];
                int count = tr.CountToTransfer;
                if (count <= 0 || !tr.HasAnyThing) continue;
                if (tr.AnyThing is Pawn)
                {
                    for (int k = 0; k < count && k < tr.things.Count; k++)
                    {
                        Pawn p = (Pawn)tr.things[k];
                        tmpPawns.Add(p);
                        units += CaravanWater.CountUnits(p.inventory.innerContainer);
                    }
                }
                else if (tr.ThingDef == water)
                {
                    units += count;
                }
            }
            float needPerDay = CaravanWater.NeedPerDay(tmpPawns);
            if (needPerDay <= 0f) { tmpPawns.Clear(); return; }
            EnsureRoute(dialog);
            float days = CaravanWater.DaysOfWater(route, needPerDay, units, out float foragedPerDay);
            tmpPawns.Clear();

            int at = info.Count;
            string foodKey = "DaysWorthOfFood".Translate(), forageKey = "ForagedFoodPerDay".Translate();
            for (int i = 0; i < info.Count; i++)
                if (info[i].key == foodKey || info[i].key == forageKey) at = i + 1;
            var lines = new List<TransferableUIUtility.ExtraInfo>
            {
                new TransferableUIUtility.ExtraInfo("AO_DaysOfWater".Translate(), CaravanWater.DaysLabel(days),
                    CaravanWater.DaysColor(days, route), CaravanWater.DaysTip(dialog.CurrentTile, route))
            };
            if (foragedPerDay > 0.05f)
                lines.Add(new TransferableUIUtility.ExtraInfo("AO_WaterForagedPerDay".Translate(),
                    "AO_WaterForagedPerDayValue".Translate(foragedPerDay.ToString("0.#")),
                    CaravanWater.LandCoversAll(route) ? CaravanWater.AbundantColor : Color.white,
                    "AO_WaterForagedPerDayTip".Translate()));
            info.InsertRange(at, lines);
        }

        private static void EnsureRoute(Dialog_FormCaravan dialog)
        {
            if (route != null && routeDialog == dialog && Time.frameCount - routeFrame < RecacheFrames) return;
            PlanetTile from = dialog.CurrentTile, to = DestinationTile(dialog);
            int ticksPerMove = to.Valid ? CaravanTicksPerMoveUtility.GetTicksPerMove(new CaravanTicksPerMoveUtility.CaravanInfo(dialog)) : 0;
            routeFrame = Time.frameCount;
            if (route != null && routeDialog == dialog && from == routeFrom && to == routeTo && ticksPerMove == routeTicksPerMove) return;
            routeDialog = dialog; routeFrom = from; routeTo = to; routeTicksPerMove = ticksPerMove;
            if (to.Valid && to != from)
                using (WorldPath path = from.Layer.Pather.FindPath(from, to, null))
                    route = CaravanWater.BuildRoute(from, to, path, 0f, ticksPerMove);
            else
                route = CaravanWater.BuildRoute(from, PlanetTile.Invalid, null, 0f, 0);
        }
    }

        [HarmonyPatch(typeof(CaravanUIUtility), nameof(CaravanUIUtility.CreateCaravanTransferableWidgets))]
    internal static class CaravanUIUtility_CreateWidgets_WaterSupplyPatch
    {
        private static readonly MethodInfo CategoryOf = AccessTools.Method(typeof(CaravanUIUtility), "GetTransferableCategory");
        private const int ItemCategory = 1, TravelSuppliesCategory = 2;

        public static void Postfix(List<TransferableOneWay> transferables, ref TransferableOneWayWidget itemsTransfer,
            ref TransferableOneWayWidget travelSuppliesTransfer, string thingCountTip, IgnorePawnsInventoryMode ignorePawnInventoryMass,
            System.Func<float> availableMassGetter, bool ignoreSpawnedCorpsesGearAndInventoryMass, PlanetTile tile)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null || CategoryOf == null || transferables == null || !transferables.Any(t => t.ThingDef == water)) return;
            List<TransferableOneWay> items = new List<TransferableOneWay>(), supplies = new List<TransferableOneWay>();
            foreach (TransferableOneWay t in transferables)
            {
                int category = (int)CategoryOf.Invoke(null, new object[] { t });
                if (t.ThingDef == water || category == TravelSuppliesCategory) supplies.Add(t);
                else if (category == ItemCategory) items.Add(t);
            }

            itemsTransfer = new TransferableOneWayWidget(items, null, null, thingCountTip, drawMass: true, ignorePawnInventoryMass,
                includePawnsMassInMassUsage: false, availableMassGetter, 0f, ignoreSpawnedCorpsesGearAndInventoryMass, tile,
                drawMarketValue: true, drawEquippedWeapon: false, drawNutritionEatenPerDay: false, drawMechEnergy: false,
                drawItemNutrition: true, drawForagedFoodPerDay: false, drawDaysUntilRot: true);
            travelSuppliesTransfer = new TransferableOneWayWidget(supplies, null, null, thingCountTip, drawMass: true, ignorePawnInventoryMass,
                includePawnsMassInMassUsage: false, availableMassGetter, 0f, ignoreSpawnedCorpsesGearAndInventoryMass, tile,
                drawMarketValue: true, drawEquippedWeapon: false, drawNutritionEatenPerDay: false, drawMechEnergy: false,
                drawItemNutrition: true, drawForagedFoodPerDay: false, drawDaysUntilRot: true);
        }
    }
}
