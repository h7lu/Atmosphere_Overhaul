using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
#if DCH
using DubsCentralHeating;
#else
using DubsBadHygiene;
#endif
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Profile;

namespace AtmosphereOverhaul.DBH
{
        public static class DbhHeat
    {
        public const float ToleranceK = 2f;
        public const float BandK = 1f;
        public const float OutletWind = 15f;
        private const int DefaultInterval = 250;
        private const string SlotPrefix = "AO.DBH.TempControl.";

        internal sealed class Controller
        {
            public Thing device;
            public readonly SourceSlots slots = new SourceSlots(SlotPrefix);
            public int lastTick = -1, interval = DefaultInterval;
            public float outlet = float.NaN, aim, u;
                        public float rate;
                        public PlumbingNet net;
            public bool active;
                        public float poolKg, condensationRate;
        }

        public const float HotSideFactor = 1.25f;

        private const float DryGoal = 0.3f, SweptShare = 0.9f;
        private const int MaxUnitsPerRun = 20;
                private const float IdleFreezerWind = 0.4f;

        [System.ThreadStatic] private static Thing device;
        private static readonly Dictionary<Thing, Controller> controllers = new Dictionary<Thing, Controller>();
        private static readonly List<Thing> scratch = new List<Thing>();

        private static readonly MethodInfo RoomSetTemperature = AccessTools.PropertySetter(typeof(Room), nameof(Room.Temperature));
        private static readonly MethodInfo VanillaControl = AccessTools.Method(typeof(GenTemperature),
            nameof(GenTemperature.ControlTemperatureTempChange), new[] { typeof(IntVec3), typeof(Map), typeof(float), typeof(float) });
        private static readonly MethodInfo RoutedWrite = AccessTools.Method(typeof(DbhHeat), nameof(SetRoomTemperature));
        private static readonly MethodInfo RoutedControl = AccessTools.Method(typeof(DbhHeat), nameof(Control));
        private static readonly MethodInfo VanillaPushHeat = AccessTools.Method(typeof(GenTemperature),
            nameof(GenTemperature.PushHeat), new[] { typeof(IntVec3), typeof(Map), typeof(float) });
        private static readonly MethodInfo RoutedHotSide = AccessTools.Method(typeof(DbhHeat), nameof(HotSide));

        public static void Patch(Harmony harmony)
        {
            Route(harmony, AccessTools.Method(typeof(CompRadiator), nameof(CompRadiator.CompTick)));
            Route(harmony, AccessTools.Method(typeof(CompRoomUnit), nameof(CompRoomUnit.CompTick)));
            Route(harmony, AccessTools.Method(typeof(CompFreezerUnit), nameof(CompFreezerUnit.CompTick)));
#if !DCH
            Route(harmony, AccessTools.Method(typeof(CompSprinkler), nameof(CompSprinkler.Cooling)));
#endif
            MethodInfo outdoor = AccessTools.Method(typeof(CompAirconBaseUnit), nameof(CompAirconBaseUnit.CompTick));
            if (outdoor != null)
                harmony.Patch(outdoor,
                    prefix: new HarmonyMethod(typeof(DbhHeat), nameof(Enter)),
                    transpiler: new HarmonyMethod(typeof(DbhHeat), nameof(HotSideTranspiler)),
                    finalizer: new HarmonyMethod(typeof(DbhHeat), nameof(Leave)));
        }

        private static IEnumerable<CodeInstruction> HotSideTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            bool replaced = false;
            foreach (CodeInstruction ins in instructions)
            {
                if (VanillaPushHeat != null && ins.Calls(VanillaPushHeat))
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call, RoutedHotSide).WithLabels(ins.labels).WithBlocks(ins.blocks);
                    continue;
                }
                yield return ins;
            }
            if (!replaced) Log.Warning("[AtmosphereOverhaul] DBH AC outdoor unit: PushHeat call not found; it keeps vanilla heat.");
        }

                public static bool HotSide(IntVec3 cell, Map map, float energy)
        {
            Thing d = device;
            CompAirconBaseUnit unit = d != null ? d.TryGetComp<CompAirconBaseUnit>() : null;
            if (unit == null || !d.Spawned || !DbhCompat.HasAtmosphere(map)) return GenTemperature.PushHeat(cell, map, energy);
            Controller c = ControllerFor(d);
            PlumbingNet net = unit.PipeComp != null ? unit.PipeComp.pipeNet : null;
            float removed = 0f;
            if (net != null)
                foreach (Controller other in controllers.Values)
                    if (other.active && other.net == net && other.rate < 0f) removed += -other.rate + other.condensationRate;
            float share = net != null && net.OutdoorUnitCapacitySum > 0f ? Mathf.Clamp01(unit.Capacity / net.OutdoorUnitCapacitySum) : 1f;
            c.rate = HotSideFactor * removed * share;
            c.outlet = float.NaN;
            c.slots.Set(d, 0, OpenCell(cell, map, d), new AtmosphereSourceRates { TemperaturePerTick = c.rate });
            return true;
        }

        private static Controller ControllerFor(Thing d)
        {
            if (!controllers.TryGetValue(d, out Controller c))
            {
                c = new Controller { device = d };
                controllers[d] = c;
                // A save restores every slot the device had. This run may write fewer.
                AtmosphereInterface.ZeroContinuousSourcesWithPrefix(d.Map, d, SlotPrefix);
            }
            int now = Find.TickManager.TicksGame;
            // Time that did not advance says nothing about how long this run has to last.
            int elapsed = now - c.lastTick;
            if (c.lastTick >= 0) c.interval = elapsed > 0 ? Mathf.Min(elapsed, GenDate.TicksPerHour) : DefaultInterval;
            c.lastTick = now;
            c.active = true;
            return c;
        }

        private static void Route(Harmony harmony, MethodInfo method)
        {
            if (method == null) return;
            harmony.Patch(method,
                prefix: new HarmonyMethod(typeof(DbhHeat), nameof(Enter)),
                transpiler: new HarmonyMethod(typeof(DbhHeat), nameof(Transpiler)),
                finalizer: new HarmonyMethod(typeof(DbhHeat), nameof(Leave)));
        }

        private static void Enter(ThingComp __instance) { device = __instance.parent; }
        private static System.Exception Leave(System.Exception __exception) { device = null; return __exception; }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int control = 0, write = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if (VanillaControl != null && ins.Calls(VanillaControl))
                {
                    control++;
                    yield return new CodeInstruction(OpCodes.Call, RoutedControl).WithLabels(ins.labels).WithBlocks(ins.blocks);
                    continue;
                }
                if (RoomSetTemperature != null && ins.Calls(RoomSetTemperature))
                {
                    write++;
                    yield return new CodeInstruction(OpCodes.Call, RoutedWrite).WithLabels(ins.labels).WithBlocks(ins.blocks);
                    continue;
                }
                yield return ins;
            }
            if (control == 0 || write == 0)
                Log.Warning("[AtmosphereOverhaul] DBH heat routing incomplete in " + original?.DeclaringType?.Name + "." + original?.Name
                    + " (thermostat calls " + control + ", room writes " + write + ").");
        }

                public static float Control(IntVec3 cell, Map map, float energyLimit, float targetTemperature)
        {
            Thing d = device;
            if (d == null || !d.Spawned || !DbhCompat.HasAtmosphere(map))
                return GenTemperature.ControlTemperatureTempChange(cell, map, energyLimit, targetTemperature);
            Controller c = ControllerFor(d);
            CompAirconIndoorUnit indoor = d.TryGetComp<CompAirconIndoorUnit>();
            c.net = indoor != null && indoor.PipeComp != null ? indoor.PipeComp.pipeNet : null;

            IntVec3 outlet = OpenCell(cell, map, d);
            bool heating = energyLimit > 0f;
            float t;
            if (!AtmosphereInterface.TryGetTemperature(map, outlet, out t)) t = d.AmbientTemperature;
            c.outlet = t;
            c.aim = targetTemperature + (heating ? ToleranceK : -ToleranceK);
            c.u = heating ? Mathf.Clamp01((c.aim - t) / BandK) : Mathf.Clamp01((t - c.aim) / BandK);
            float perTick = Mathf.Abs(energyLimit) / c.interval;
            c.rate = (heating ? 1f : -1f) * c.u * perTick;
            bool freezer = !heating && indoor != null && d.TryGetComp<CompFreezerUnit>() != null;
            bool fan = !heating && indoor != null && (c.u > 0f || freezer);
            Vector2 wind = Vector2.zero;
            IntVec3 outlet2 = IntVec3.Invalid;
            bool deep = false;
            if (!heating && indoor != null)
            {

                IntVec3 dir = (outlet - d.Position) != IntVec3.Zero ? outlet - d.Position : AwayFromWall(d, map);
                IntVec3 step = Mathf.Abs(dir.x) >= Mathf.Abs(dir.z) ? new IntVec3(dir.x > 0 ? 1 : -1, 0, 0) : new IntVec3(0, 0, dir.z > 0 ? 1 : -1);
                outlet2 = outlet + step;
                deep = outlet2.InBounds(map) && !outlet2.Impassable(map);
                if (fan) wind = new Vector2(dir.x, dir.z).normalized * OutletWind * (c.u > 0f ? 1f : IdleFreezerWind);
            }
            AtmosphereSourceRates rates = new AtmosphereSourceRates
            {
                TemperaturePerTick = deep ? c.rate * 0.5f : c.rate,
                MaintainTargetWind = fan,
                TargetWind = wind,
                TargetWindBlendPerTick = 0.1f
            };
            c.slots.Set(d, 0, outlet, rates);
            if (deep)
            {
                c.slots.Set(d, 1, outlet2, rates);
                c.slots.ZeroFrom(d, 2);
            }
            else c.slots.ZeroFrom(d, 1);
            if (!heating && indoor != null) Condense(map, c, d, outlet, deep ? outlet2 : IntVec3.Invalid, fan);
            return c.u * energyLimit;
        }

                private static void Condense(Map map, Controller c, Thing d, IntVec3 a, IntVec3 b, bool on)
        {
            c.condensationRate = 0f;
            if (!on) return;
            AtmosphereMapComponent atmosphere = map.GetComponent<AtmosphereMapComponent>();
            LocalAtmosphereSettings settings = atmosphere != null ? atmosphere.Settings : null;
            if (settings == null) return;
            float share = Mathf.Clamp01(SweptShare * c.interval / 250f);
            float latent = FacilityMath.Latent(atmosphere);
            float heat = CondenseCell(map, a, settings, share, latent, ref c.poolKg);
            if (b.IsValid) heat += CondenseCell(map, b, settings, share, latent, ref c.poolKg);
            c.condensationRate = heat / c.interval;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) { c.poolKg = 0f; return; }
            int units = Mathf.Min(MaxUnitsPerRun, Mathf.FloorToInt(c.poolKg / WaterMath.KgPerUnit));
            if (units < 1) return;
            c.poolKg = Mathf.Max(0f, c.poolKg - units * WaterMath.KgPerUnit);
            Thing drop = ThingMaker.MakeThing(water);
            drop.stackCount = units;
            HydrationHooks.CondensateMade?.Invoke(drop);
            if (!GenPlace.TryPlaceThing(drop, a, map, ThingPlaceMode.Near)) drop.Destroy();
        }

                private static float CondenseCell(Map map, IntVec3 cell, LocalAtmosphereSettings settings, float share, float latent, ref float poolKg)
        {
            float celsius, vapor, mist;
            if (!AtmosphereInterface.TryGetTemperature(map, cell, out celsius)) return 0f;
            float removedVapor = 0f, removedMist = 0f;
            if (AtmosphereInterface.TryGetAbsoluteVapor(map, cell, out vapor))
                removedVapor = Mathf.Max(0f, vapor - DryGoal * AtmosphereThermodynamicKernel.VaporCapacity(celsius, settings)) * share;
            if (AtmosphereInterface.TryGetMist(map, cell, out mist)) removedMist = Mathf.Max(0f, mist) * share;
            if (removedVapor <= 0f && removedMist <= 0f) return 0f;
            if (removedVapor > 0f) AtmosphereInterface.AddMoistureDelta(map, cell, -removedVapor);
            if (removedMist > 0f) AtmosphereInterface.AddMistDelta(map, cell, -removedMist);
            poolKg += (removedVapor + removedMist) / WaterMath.HpaCellPerKg(celsius);
            return removedVapor * latent;
        }

                public static void SetRoomTemperature(Room room, float value)
        {
            if (room == null) return;
            if (device != null && DbhCompat.HasAtmosphere(room.Map)) return;
            room.Temperature = value;
        }

        private static IntVec3 OpenCell(IntVec3 cell, Map map, Thing d)
        {
            if (cell.InBounds(map) && !cell.Impassable(map)) return cell;
            IntVec3 front = d.Position + AwayFromWall(d, map);
            if (front.InBounds(map) && !front.Impassable(map)) return front;
            foreach (IntVec3 n in GenAdj.CellsAdjacentCardinal(d))
                if (n.InBounds(map) && !n.Impassable(map)) return n;
            return cell;
        }

                private static IntVec3 AwayFromWall(Thing d, Map map)
        {
            IntVec3 f = d.Rotation.FacingCell;
            IntVec3 ahead = d.Position + f;
            return ahead.InBounds(map) && ahead.Impassable(map) ? -f : f;
        }

                internal static void Maintain(Map map)
        {
            int now = Find.TickManager.TicksGame;
            scratch.Clear();
            foreach (KeyValuePair<Thing, Controller> pair in controllers)
            {
                Thing d = pair.Key;
                Controller c = pair.Value;
                if (d.Destroyed || !d.Spawned) { scratch.Add(d); continue; }
                if (d.Map != map || !c.active || now - c.lastTick <= 2 * c.interval + 10) continue;
                c.slots.ZeroFrom(d, 0);
                c.active = false;
                c.u = 0f;
                c.rate = 0f;
                c.condensationRate = 0f;
            }
            for (int i = 0; i < scratch.Count; i++) controllers.Remove(scratch[i]);
            scratch.Clear();
        }

        // Things compare by id, so a reloaded device would find the controller of its
        // unloaded self, including a last tick from later in the abandoned game.
        internal static void ClearAll() { controllers.Clear(); }

        internal static void Remove(Thing d, Map map)
        {
            if (d != null && controllers.TryGetValue(d, out Controller c))
            {
                c.slots.RemoveAll(d, map);
                controllers.Remove(d);
            }
        }

        internal static string Inspect(Thing d)
        {
            if (d == null || !controllers.TryGetValue(d, out Controller c) || !c.active || float.IsNaN(c.outlet)) return null;
#if DCH
            return "AO_DCH_Outlet".Translate(
#else
            return "AO_DBH_Outlet".Translate(
#endif
                c.outlet.ToStringTemperature("F0"), c.aim.ToStringTemperature("F0"),
                c.u.ToStringPercent("0"));
        }
    }

    [HarmonyPatch(typeof(MemoryUtility), nameof(MemoryUtility.ClearAllMapsAndWorld))]
    internal static class MemoryUtility_ClearAllMapsAndWorld_DbhHeatPatch
    {
        public static void Prefix() { DbhHeat.ClearAll(); }
    }

        [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.GetInspectString))]
    internal static class ThingWithComps_GetInspectString_DbhHeatPatch
    {
        public static void Postfix(ThingWithComps __instance, ref string __result)
        {
            string line = DbhHeat.Inspect(__instance);
            if (line != null) __result = string.IsNullOrEmpty(__result) ? line : __result + "\n" + line;
        }
    }
        [HarmonyPatch(typeof(Building_CeilingFan), nameof(Building_CeilingFan.Tick))]
    internal static class Building_CeilingFan_Tick_DbhPatch
    {
        private static readonly AccessTools.FieldRef<Building_CeilingFan, float> TargetSpeed =
            AccessTools.FieldRefAccess<Building_CeilingFan, float>("targetspeed");
        private static readonly ConditionalWeakTable<Building_CeilingFan, SourceSlots> slots =
            new ConditionalWeakTable<Building_CeilingFan, SourceSlots>();

        public const float WindLow = 0.5f, WindHigh = 1.5f;

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Building_CeilingFan __instance)
        {
            Building_CeilingFan fan = __instance;
            if (!fan.Spawned || !DbhCompat.HasAtmosphere(fan.Map)) return true;
            fan.FanRotation += fan.FanSpeed;
            if (fan.FanRotation > 360f) fan.FanRotation = 0f;
            fan.FanSpeed = DubUtils.FInterpTo(fan.FanSpeed, TargetSpeed(fan), 0.016f, 0.08f);
            if (!fan.IsHashIntervalTick(250)) return false;

            CompFlickable flick = fan.GetComp<CompFlickable>();
            bool on = fan.powerComp != null && fan.powerComp.PowerOn && (flick == null || flick.SwitchIsOn);
            float n = Mathf.Clamp01(Mathf.InverseLerp(10f, 40f, fan.AmbientTemperature));
            TargetSpeed(fan) = on ? 2f + 3f * n : 0f;
            if (fan.powerComp != null) fan.powerComp.PowerOutput = on ? -fan.powerComp.Props.PowerConsumption : -15f;
            float wind = on ? Mathf.Lerp(WindLow, WindHigh, n) : 0f;

            SourceSlots s = slots.GetValue(fan, f => new SourceSlots("AO.DBH.CeilingFan."));
            Map map = fan.Map;
            Vector3 centre = fan.TrueCenter();
            float rim = Mathf.Max(fan.def.size.x, fan.def.size.z) * 0.5f;
            float reach = rim + 2f;
            CellRect area = fan.OccupiedRect().ExpandedBy(3);
            int slot = 0;
            foreach (IntVec3 c in area)
            {
                if (!c.InBounds(map) || c.Impassable(map)) continue;
                float dx = c.x + 0.5f - centre.x, dz = c.z + 0.5f - centre.z;
                float r = Mathf.Sqrt(dx * dx + dz * dz);
                if (r < 0.3f || r > reach) continue;

                float profile = r < rim ? r / Mathf.Max(0.5f, rim) : Mathf.Lerp(1f, 0.4f, Mathf.Clamp01((r - rim - 1f) / 1f));
                Vector2 radial = new Vector2(dx / r, dz / r);
                Vector2 dir = (new Vector2(-radial.y, radial.x) + 0.3f * radial).normalized;
                s.Set(fan, slot++, c, new AtmosphereSourceRates
                {
                    MaintainTargetWind = wind > 0f,
                    TargetWind = dir * (wind * profile),
                    TargetWindBlendPerTick = 0.05f
                });
            }
            s.ZeroFrom(fan, slot);
            return false;
        }

        internal static void Remove(Building_CeilingFan fan, Map map)
        {
            if (slots.TryGetValue(fan, out SourceSlots s)) { s.RemoveAll(fan, map); slots.Remove(fan); }
        }
    }

    [HarmonyPatch(typeof(Building), nameof(Building.DeSpawn))]
    internal static class Building_DeSpawn_DbhCeilingFanPatch
    {
        public static void Prefix(Building __instance)
        {
            if (!__instance.Spawned) return;
            if (__instance is Building_CeilingFan fan) Building_CeilingFan_Tick_DbhPatch.Remove(fan, __instance.Map);
            DbhHeat.Remove(__instance, __instance.Map);
        }
    }

#if !DCH
        public sealed class DbhSteamMapComponent : MapComponent
    {
        private enum Kind { None, Shower, Bath, HotTub, Sauna }

        private struct Rate { public float kgPerHour, mistShare, bowen; }

        private static readonly Rate Shower = new Rate { kgPerHour = 0.6f, mistShare = 0.15f, bowen = 0.15f };
        private static readonly Rate Bath = new Rate { kgPerHour = 0.2f, mistShare = 0.05f, bowen = 0.5f };
        private static readonly Rate HotTub = new Rate { kgPerHour = 0.6f, mistShare = 0.05f, bowen = 0.5f };
        private static readonly Rate Sauna = new Rate { kgPerHour = 0.8f, mistShare = 0.1f, bowen = 0f };

        private const int Interval = 60;
        private const float LatentJPerKg = 2.5e6f;
                private const float CellJPerK = 6030f;

        private static Dictionary<JobDef, Kind> kinds;
        private readonly List<IntVec3> cells = new List<IntVec3>();

        public DbhSteamMapComponent(Map map) : base(map) { }

        private static Kind KindOf(JobDef def)
        {
            if (kinds == null)
            {
                kinds = new Dictionary<JobDef, Kind>();
                foreach (JobDef j in DefDatabase<JobDef>.AllDefsListForReading)
                {
                    string n = j.driverClass != null ? j.driverClass.Name : null;
                    Kind k = n == "JobDriver_takeShower" ? Kind.Shower : n == "JobDriver_takeBath" ? Kind.Bath
                        : n == "JobDriver_UseHotTub" ? Kind.HotTub : n == "JobDriver_UseSauna" ? Kind.Sauna : Kind.None;
                    if (k != Kind.None) kinds[j] = k;
                }
            }
            return def != null && kinds.TryGetValue(def, out Kind kind) ? kind : Kind.None;
        }

        public override void MapComponentTick()
        {
            if (Find.TickManager.TicksGame % Interval != 0 || !DbhCompat.HasAtmosphere(map)) return;
            if (Find.TickManager.TicksGame % 240 == 0) DbhHeat.Maintain(map);
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                Kind kind = KindOf(p.CurJobDef);
                if (kind == Kind.None) continue;
                Thing fixture = p.CurJob.targetA.Thing;
                if (kind == Kind.Sauna) fixture = SaunaHeater(p) ?? fixture;
                if (fixture == null || !fixture.Spawned) continue;
                if (kind != Kind.Sauna && !fixture.OccupiedRect().ExpandedBy(1).Contains(p.Position)) continue;
                Rate r = kind == Kind.Shower ? Shower : kind == Kind.Bath ? Bath : kind == Kind.HotTub ? HotTub : Sauna;
                Emit(fixture, p, r);
            }
        }

        private Thing SaunaHeater(Pawn p)
        {
            Room room = p.GetRoom();
            if (room == null || room.PsychologicallyOutdoors) return null;
            foreach (Thing t in room.ContainedAndAdjacentThings)
                if (t is ThingWithComps twc && twc.GetComp<Comp_SaunaHeater>() != null) return t;
            return null;
        }

        private void Emit(Thing fixture, Pawn p, Rate r)
        {
            cells.Clear();
            foreach (IntVec3 c in fixture.OccupiedRect())
                if (c.InBounds(map) && !c.Impassable(map)) cells.Add(c);
            if (cells.Count == 0)
                foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(fixture))
                    if (c.InBounds(map) && !c.Impassable(map)) cells.Add(c);
            if (cells.Count == 0) cells.Add(p.Position);

            float kg = r.kgPerHour * Interval / GenDate.TicksPerHour / cells.Count;
            float heatK = r.bowen * LatentJPerKg * kg / CellJPerK;
            for (int i = 0; i < cells.Count; i++)
            {
                IntVec3 c = cells[i];
                if (!AtmosphereInterface.TryGetTemperature(map, c, out float celsius)) celsius = p.AmbientTemperature;
                float hpaPerKg = WaterMath.HpaCellPerKg(celsius);
                AtmosphereInterface.AddMoistureDelta(map, c, kg * (1f - r.mistShare) * hpaPerKg);
                if (r.mistShare > 0f) AtmosphereInterface.AddMistDelta(map, c, kg * r.mistShare * hpaPerKg);
                if (heatK > 0f) AtmosphereInterface.AddTemperatureDelta(map, c, heatK);
            }
        }
    }
#endif
}
