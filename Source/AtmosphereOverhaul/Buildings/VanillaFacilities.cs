using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AtmosphereOverhaul.Pawns;
using AtmosphereOverhaul.Plants;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{

    public sealed class AO_FacilityExtension : DefModExtension
    {
        public float heatFactor = 1f;
        public float outletWindSpeed = 15f;
        public float outletToleranceK = 2f;
        public float steamVolumeFactor = 1f;
        public float steamCelsius = 100f;
        public float steamMistGramsPerCubicMetre = 5f;
        public float turbineReferenceSpeed = 5f;
        public float turbineSafeSpeed = 30f;
        public float fireSize = -1f;
        public int burnsOxygen = -1;
        public float pusherHeatFactor = -1f;

        public static readonly AO_FacilityExtension Default = new AO_FacilityExtension();

        public static AO_FacilityExtension For(ThingDef def)
        {
            AO_FacilityExtension e = def != null ? def.GetModExtension<AO_FacilityExtension>() : null;
            return e ?? Default;
        }
    }

    internal static class FacilityMath
    {
        public const float TicksPerSecond = 60f;
        public const float StandardDensity = 1.225f;

        public static AtmosphereMapComponent Atmosphere(Thing t)
        {
            return t != null && t.Spawned ? t.Map.GetComponent<AtmosphereMapComponent>() : null;
        }

        public static float Celsius(Map map, IntVec3 cell, Thing fallback)
        {
            float c;
            return AtmosphereInterface.TryGetTemperature(map, cell, out c) ? c : fallback.AmbientTemperature;
        }

        public static float Latent(AtmosphereMapComponent atmosphere)
        {
            LocalAtmosphereSettings s = atmosphere != null ? atmosphere.Settings : null;
            return s != null && s.LatentHeatPerUnit > 0f ? s.LatentHeatPerUnit : 2.5f;
        }

        public static float Density(Map map, IntVec3 cell, Thing fallback)
        {
            float pascals = GasTankMath.StoredKPa(map, cell) * 1000f;
            return pascals / (287.05f * Mathf.Max(1f, Celsius(map, cell, fallback) + 273.15f));
        }
    }

    internal sealed class SourceSlots
    {
        private readonly string prefix;
        private readonly List<AtmosphereSourceHandle> handles = new List<AtmosphereSourceHandle>();

        public SourceSlots(string prefix) { this.prefix = prefix; }

        public void Set(Thing owner, int slot, IntVec3 cell, AtmosphereSourceRates rates)
        {
            Map map = owner.Map;
            while (handles.Count <= slot) handles.Add(AtmosphereSourceHandle.Invalid);
            AtmosphereSourceHandle h = handles[slot];
            if (!h.IsValid) AtmosphereInterface.TryGetContinuousSourceHandle(map, owner, prefix + slot, out h);
            if (!h.IsValid || !AtmosphereInterface.UpdateContinuousSource(map, owner, h, cell, rates))
                h = AtmosphereInterface.RegisterContinuousSource(map, owner, prefix + slot, cell, rates);
            handles[slot] = h;
        }

        public void ZeroFrom(Thing owner, int from)
        {
            for (int i = from; i < handles.Count; i++)
                if (handles[i].IsValid) AtmosphereInterface.UpdateContinuousSource(owner.Map, owner, handles[i], default(AtmosphereSourceRates));
        }

        public void RemoveAll(Thing owner, Map map)
        {
            if (map != null) AtmosphereInterface.UnregisterContinuousSources(map, owner);
            handles.Clear();
        }
    }

        public sealed class AO_OutletLayout : DefModExtension
    {
        public List<IntVec3> heatCells;
        public List<IntVec3> coldCells;
        public List<IntVec3> hotCells;
                public float hotSideFactor = 1.25f;

        public static AO_OutletLayout For(ThingDef def) { return def != null ? def.GetModExtension<AO_OutletLayout>() : null; }
    }

    public sealed class CompProperties_TempControlAtmosphere : CompProperties
    {
        public CompProperties_TempControlAtmosphere() { compClass = typeof(CompTempControlAtmosphere); }
    }

    public sealed class CompTempControlAtmosphere : ThingComp
    {
        private const float BandK = 1f;
        private readonly SourceSlots slots = new SourceSlots("AO.TempControl.");
        private float lastOutlet = float.NaN, lastAim, lastEfficiency = 1f;
        private bool ran;
        private int lastRunTick = -1;

        public override void CompTickRare()
        {
            base.CompTickRare();
            if (parent is Building_TempControl b && parent.Spawned && lastRunTick != Find.TickManager.TicksGame
                && FacilityMath.Atmosphere(parent) != null) Run(b);
        }

        private bool IsCooler(CompTempControl control)
        {
            if (parent is Building_Cooler) return true;
            return control != null && control.Props.energyPerSecond < 0f && !(parent is Building_Heater);
        }

        private const float AcDryGoal = 0.3f, AcSweptShare = 0.9f;
        private const int AcMaxUnitsPerRun = 20;
        private float waterPoolKg;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref waterPoolKg, "acWaterPoolKg");
        }

        private float Dehumidify(Map map, List<IntVec3> cold, IntVec3 hot, bool active)
        {
            if (!active || cold.Count == 0) return 0f;
            AtmosphereMapComponent atmosphere = FacilityMath.Atmosphere(parent);
            LocalAtmosphereSettings settings = atmosphere != null ? atmosphere.Settings : null;
            if (settings == null) return 0f;
            float latent = FacilityMath.Latent(atmosphere);
            float before = waterPoolKg;
            for (int i = 0; i < cold.Count; i++) DehumidifyCell(map, cold[i], hot, settings, latent);
            float made = waterPoolKg - before;
            ThingDef water = AO_WaterDefOf.AO_Water;
            if (water == null) { waterPoolKg = 0f; return made; }
            int units = Mathf.Min(AcMaxUnitsPerRun, Mathf.FloorToInt(waterPoolKg / WaterMath.KgPerUnit));
            if (units < 1) return made;
            waterPoolKg = Mathf.Max(0f, waterPoolKg - units * WaterMath.KgPerUnit);
            Thing drop = ThingMaker.MakeThing(water);
            drop.stackCount = units;
            HydrationHooks.CondensateMade?.Invoke(drop);
            if (!GenPlace.TryPlaceThing(drop, cold[0], map, ThingPlaceMode.Near)) drop.Destroy();
            return made;
        }

        private void DehumidifyCell(Map map, IntVec3 cell, IntVec3 hot, LocalAtmosphereSettings settings, float latent)
        {
            float celsius, vapor, mist;
            if (!AtmosphereInterface.TryGetTemperature(map, cell, out celsius)) return;
            float removedVapor = 0f, removedMist = 0f;
            if (AtmosphereInterface.TryGetAbsoluteVapor(map, cell, out vapor))
                removedVapor = Mathf.Max(0f, vapor - AcDryGoal * AtmosphereThermodynamicKernel.VaporCapacity(celsius, settings)) * AcSweptShare;
            if (AtmosphereInterface.TryGetMist(map, cell, out mist)) removedMist = Mathf.Max(0f, mist) * AcSweptShare;
            if (removedVapor <= 0f && removedMist <= 0f) return;
            if (removedVapor > 0f)
            {
                AtmosphereInterface.AddMoistureDelta(map, cell, -removedVapor);
                AtmosphereInterface.AddTemperatureDelta(map, hot, removedVapor * latent);
            }
            if (removedMist > 0f) AtmosphereInterface.AddMistDelta(map, cell, -removedMist);
            waterPoolKg += (removedVapor + removedMist) / WaterMath.HpaCellPerKg(celsius);
        }

        private IAtmosphereTempControlHook[] hooks;
        private int hooksVersion = -1;
        private float lastRate, lastCondensedKg;
        private static readonly List<IntVec3> TmpHeat = new List<IntVec3>(), TmpCold = new List<IntVec3>(), TmpHot = new List<IntVec3>();

        public void Run(Building_TempControl b)
        {
            ran = true;
            lastRunTick = Find.TickManager.TicksGame;
            CompPowerTrader power = b.compPowerTrader;
            CompTempControl control = b.compTempControl;
            if (power == null || control == null) return;
            if (hooks == null || hooksVersion != TempControlHooks.Version)
            {
                hooks = TempControlHooks.Resolve(parent);
                hooksVersion = TempControlHooks.Version;
            }
            var request = new AtmosphereTempControlRequest
            {
                TargetCelsius = control.TargetTemperature, OutputScale = 1f, WindScale = 1f,
                Mode = AtmosphereTempControlMode.Auto, ManagePower = true
            };
            for (int i = 0; i < hooks.Length; i++)
            {
                try { hooks[i].BeforeRun(b, ref request); }
                catch (System.Exception e) { Log.ErrorOnce("[AtmosphereOverhaul] Temperature control hook " + hooks[i].GetType() + " failed: " + e, hooks[i].GetHashCode() ^ 0x71c3); }
            }
            AO_FacilityExtension ext = AO_FacilityExtension.For(parent.def);
            float scale = float.IsNaN(request.OutputScale) ? 1f : Mathf.Max(0f, request.OutputScale);
            float fullRate = Mathf.Abs(control.Props.energyPerSecond) * ext.heatFactor * scale / FacilityMath.TicksPerSecond;
            bool coolerType = IsCooler(control);
            bool cooling = request.Mode == AtmosphereTempControlMode.Cool || (request.Mode == AtmosphereTempControlMode.Auto && coolerType);
            lastRate = 0f;
            lastCondensedKg = 0f;
            float u = 0f;
            if (request.SkipOutput)
            {
                slots.ZeroFrom(parent, 0);
                lastOutlet = float.NaN;
            }
            else if (!power.PowerOn || request.Mode == AtmosphereTempControlMode.Off)
                slots.ZeroFrom(parent, 0);
            else
                u = cooling ? RunCooler(request, ext, fullRate) : RunHeater(request, ext, fullRate, coolerType);
            bool high = u > 0f;
            if (request.ManagePower)
            {
                control.operatingAtHighPower = high;
                if (power.PowerOn)
                    power.PowerOutput = high ? -power.Props.PowerConsumption : -power.Props.PowerConsumption * control.Props.lowPowerConsumptionFactor;
            }
            if (hooks.Length == 0) return;
            var result = new AtmosphereTempControlResult
            {
                Ran = high, Cooling = cooling, Drive = u, Efficiency = lastEfficiency, OutletCelsius = lastOutlet,
                AimCelsius = lastAim, RoomRateKelvinPerTick = lastRate, CondensedKg = lastCondensedKg
            };
            for (int i = 0; i < hooks.Length; i++)
            {
                try { hooks[i].AfterRun(b, ref result); }
                catch (System.Exception e) { Log.ErrorOnce("[AtmosphereOverhaul] Temperature control hook " + hooks[i].GetType() + " failed: " + e, hooks[i].GetHashCode() ^ 0x71c4); }
            }
        }

                private void OutletCells(List<IntVec3> offsets, IntVec3 dir, List<IntVec3> into)
        {
            into.Clear();
            Map map = parent.Map;
            if (offsets != null && offsets.Count > 0)
            {
                for (int i = 0; i < offsets.Count; i++)
                {
                    IntVec3 c = parent.Position + offsets[i].RotatedBy(parent.Rotation);
                    if (c.InBounds(map) && (c == parent.Position || !c.Impassable(map))) into.Add(c);
                }
                return;
            }
            IntVec3 first = parent.Position + dir, second = first + dir;
            if (!first.InBounds(map) || first.Impassable(map)) return;
            into.Add(first);
            if (second.InBounds(map) && !second.Impassable(map)) into.Add(second);
        }

        private float RunHeater(AtmosphereTempControlRequest request, AO_FacilityExtension ext, float fullRate, bool coolerType)
        {
            Map map = parent.Map;
            AO_OutletLayout layout = AO_OutletLayout.For(parent.def);
            IntVec3 south = IntVec3.South.RotatedBy(parent.Rotation);
            List<IntVec3> cells = TmpHeat;

            if (layout != null && layout.heatCells != null && layout.heatCells.Count > 0) OutletCells(layout.heatCells, south, cells);
            else if (coolerType) OutletCells(layout != null ? layout.coldCells : null, south, cells);
            else { cells.Clear(); cells.Add(parent.Position); }
            if (cells.Count == 0)
            {
                slots.ZeroFrom(parent, 0);
                lastOutlet = float.NaN;
                return 0f;
            }
            float t = FacilityMath.Celsius(map, cells[0], parent);
            lastOutlet = t;
            lastAim = request.TargetCelsius + ext.outletToleranceK;
            lastEfficiency = t <= 200f ? 1f : Mathf.Clamp01((300f - t) / 100f);
            float u = Mathf.Clamp01((lastAim - t) / BandK) * (lastEfficiency > 0f ? 1f : 0f);
            float perCell = u * lastEfficiency * fullRate / cells.Count;

            float wind = coolerType && u > 0f ? ext.outletWindSpeed * Mathf.Max(0f, request.WindScale) : 0f;
            var rates = new AtmosphereSourceRates
            {
                TemperaturePerTick = perCell,
                MaintainTargetWind = wind > 0f,
                TargetWind = new Vector2(south.x, south.z) * wind,
                TargetWindBlendPerTick = wind > 0f ? 0.1f : 0f
            };
            for (int i = 0; i < cells.Count; i++) slots.Set(parent, i, cells[i], rates);
            slots.ZeroFrom(parent, cells.Count);
            lastRate = perCell * cells.Count;
            return u;
        }

        private float RunCooler(AtmosphereTempControlRequest request, AO_FacilityExtension ext, float fullRate)
        {
            Map map = parent.Map;
            IntVec3 south = IntVec3.South.RotatedBy(parent.Rotation), north = IntVec3.North.RotatedBy(parent.Rotation);
            AO_OutletLayout layout = AO_OutletLayout.For(parent.def);
            List<IntVec3> cold = TmpCold, hot = TmpHot;

            OutletCells(layout != null ? layout.coldCells : null, south, cold);
            OutletCells(layout != null ? layout.hotCells : null, north, hot);
            if (cold.Count == 0 || hot.Count == 0)
            {
                slots.ZeroFrom(parent, 0);
                lastOutlet = float.NaN;
                return 0f;
            }
            float tc = FacilityMath.Celsius(map, cold[0], parent), th = FacilityMath.Celsius(map, hot[0], parent);
            float gap = Mathf.Max(0f, Mathf.Max(th - tc, th - 40f));
            lastEfficiency = 1f / (1f + gap / 65f) * Mathf.Clamp01((tc + 273.15f) / 150f);
            lastOutlet = tc;
            lastAim = request.TargetCelsius - ext.outletToleranceK;
            float u = Mathf.Clamp01((tc - lastAim) / BandK) * (lastEfficiency > 0f ? 1f : 0f);
            float rate = u * lastEfficiency * fullRate;

            bool high = u > 0f;
            float wind = high ? ext.outletWindSpeed * Mathf.Max(0f, request.WindScale) : 0f;
            float hotFactor = layout != null ? layout.hotSideFactor : 1.25f;
            AtmosphereSourceRates coldRates = new AtmosphereSourceRates
            {
                TemperaturePerTick = -rate / cold.Count,
                MaintainTargetWind = high,
                TargetWind = new Vector2(south.x, south.z) * wind,
                TargetWindBlendPerTick = 0.1f
            };
            AtmosphereSourceRates hotRates = new AtmosphereSourceRates
            {
                TemperaturePerTick = rate * hotFactor / hot.Count,
                MaintainTargetWind = high,
                TargetWind = new Vector2(north.x, north.z) * wind,
                TargetWindBlendPerTick = 0.1f
            };
            int slot = 0;
            for (int i = 0; i < cold.Count; i++) slots.Set(parent, slot++, cold[i], coldRates);
            for (int i = 0; i < hot.Count; i++) slots.Set(parent, slot++, hot[i], hotRates);
            slots.ZeroFrom(parent, slot);
            lastRate = -rate;
            lastCondensedKg = Dehumidify(map, cold, hot[0], high);
            return u;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            slots.RemoveAll(parent, map);
            base.PostDeSpawn(map, mode);
        }

        public override string CompInspectStringExtra()
        {
            if (!ran || float.IsNaN(lastOutlet)) return null;
            return "AO_FacilityOutlet".Translate(lastOutlet.ToStringTemperature("F0"), lastAim.ToStringTemperature("F0"),
                lastEfficiency.ToStringPercent("0"));
        }
    }

    [StaticConstructorOnStartup]
    public static class FacilityCompInjection
    {
        static FacilityCompInjection()
        {
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def.thingClass == null || def.HasComp(typeof(CompTempControlAtmosphere))) continue;
                bool classic = typeof(Building_Heater).IsAssignableFrom(def.thingClass) || typeof(Building_Cooler).IsAssignableFrom(def.thingClass);
                if (!classic && !(typeof(Building_TempControl).IsAssignableFrom(def.thingClass) && def.GetCompProperties<CompProperties_TempControl>() != null)) continue;
                if (def.comps == null) def.comps = new List<CompProperties>();
                var props = new CompProperties_TempControlAtmosphere();
                def.comps.Add(props);
                props.ResolveReferences(def);
            }
        }
    }

    [StaticConstructorOnStartup]
    public static class TempControlSubclassPatches
    {
        static TempControlSubclassPatches()
        {
            HarmonyLib.Harmony harmony = AtmosphereOverhaulMod.Harmony;
            if (harmony == null) return;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(TempControlSubclassPatches), nameof(Prefix));
            var finalizer = new HarmonyLib.HarmonyMethod(typeof(TempControlSubclassPatches), nameof(Finalizer));
            foreach (System.Type type in GenTypes.AllSubclasses(typeof(Building_TempControl)))
            {
                if (type.IsAbstract || type == typeof(Building_Heater) || type == typeof(Building_Cooler)) continue;
                System.Reflection.MethodInfo method = HarmonyLib.AccessTools.DeclaredMethod(type, "TickRare", System.Type.EmptyTypes);
                if (method == null || method.IsAbstract) continue;
                try { harmony.Patch(method, prefix: prefix, finalizer: finalizer); }
                catch (System.Exception e) { Log.Warning("[AtmosphereOverhaul] Could not patch " + type + ".TickRare for temperature control: " + e.Message); }
            }
        }

        public static void Prefix(Building_TempControl __instance, out bool __state)
        {
            __state = !AtmosphereOverhaul.Patches.FacilityPatchUtility.RunTempControl(__instance);
            if (__state) AtmosphereOverhaul.Patches.RoomTemperatureWriteHook.Enter();
        }

        public static void Finalizer(bool __state)
        {
            if (__state) AtmosphereOverhaul.Patches.RoomTemperatureWriteHook.Exit();
        }
    }

    public sealed class CompProperties_EvaporativeCooler : CompProperties
    {
        public float heatPerSecond = 11f;
        public float deficitReferenceHpa = 20f;
        public float unitsPerDay = 30f;
        public float minCelsius = 17f;
        public CompProperties_EvaporativeCooler() { compClass = typeof(CompEvaporativeCooler); }
    }

    public sealed class CompEvaporativeCooler : ThingComp
    {
        private const int Interval = 250;
        private readonly SourceSlots slots = new SourceSlots("AO.Evaporative.");
        private readonly List<IntVec3> cells = new List<IntVec3>();
        private float lastDrying = -1f;
        private CompProperties_EvaporativeCooler Props { get { return (CompProperties_EvaporativeCooler)props; } }

        public float DryingPower { get { return Mathf.Max(0f, lastDrying); } }

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned || !parent.IsHashIntervalTick(Interval)) return;
            AtmosphereMapComponent atmosphere = FacilityMath.Atmosphere(parent);
            if (atmosphere == null) return;
            Map map = parent.Map;
            WaterMath.RefreshCells(parent, cells);
            CompRefuelable water = parent.GetComp<CompRefuelable>();
            float t = FacilityMath.Celsius(map, parent.Position, parent);
            float vapor;
            if (!AtmosphereInterface.TryGetAbsoluteVapor(map, parent.Position, out vapor)) vapor = 0f;
            float f = Mathf.Clamp01((PlantGasExchange.SaturationHpa(t) - vapor) / Mathf.Max(0.1f, Props.deficitReferenceHpa));
            if (t <= Props.minCelsius || water == null || !water.HasFuel) f = 0f;
            lastDrying = f;
            float heatPerTick = f * Props.heatPerSecond * AO_FacilityExtension.For(parent.def).heatFactor / FacilityMath.TicksPerSecond / cells.Count;
            float latent = FacilityMath.Latent(atmosphere);
            for (int i = 0; i < cells.Count; i++)
                slots.Set(parent, i, cells[i], new AtmosphereSourceRates { TemperaturePerTick = -heatPerTick, MoisturePerTick = heatPerTick / latent });
            slots.ZeroFrom(parent, cells.Count);
            if (f > 0f) water.ConsumeFuel(f * Props.unitsPerDay * Interval / 60000f);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            slots.RemoveAll(parent, map);
            base.PostDeSpawn(map, mode);
        }

        public override string CompInspectStringExtra()
        {
            if (lastDrying < 0f) return null;
            return "AO_EvaporativeCoolerInspect".Translate(lastDrying.ToStringPercent("0"), (lastDrying * Props.unitsPerDay).ToString("0.#"));
        }
    }

    public static class SteamGeyserRelease
    {
        public const float CubicMetresPerSecond = 1.5f;
        private const int PushInterval = 20;

        private static readonly List<IntVec3> cells = new List<IntVec3>();

        public static void PushHeat(Thing t, float energy)
        {
            if (t is Building_SteamGeyser && Release(t, false)) return;
            if (t is ThingWithComps twc && twc.GetComp<CompPowerPlantSteam>() != null && Release(t, true)) return;
            GenTemperature.PushHeat(t, energy);
        }

        private static bool Release(Thing source, bool aroundEdge)
        {
            AtmosphereMapComponent atmosphere = FacilityMath.Atmosphere(source);
            if (atmosphere == null) return false;
            Map map = source.Map;
            cells.Clear();
            if (aroundEdge && BuildingAtmosphereExtension.For(source.def).airPassable)
            {
                Thing geyser = source.Map.thingGrid.ThingAt(source.Position, ThingDefOf.SteamGeyser);
                if (geyser != null) { source = geyser; aroundEdge = false; }
            }
            if (aroundEdge)
            {
                foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(source))
                    if (c.InBounds(map) && !c.Impassable(map)) cells.Add(c);
            }
            else
                foreach (IntVec3 c in source.OccupiedRect())
                    if (c.InBounds(map)) cells.Add(c);
            if (cells.Count == 0) return true;
            AO_FacilityExtension ext = AO_FacilityExtension.For(DefDatabase<ThingDef>.GetNamedSilentFail("SteamGeyser") ?? source.def);
            int n = cells.Count;
            float cellVolumes = CubicMetresPerSecond * ext.steamVolumeFactor * PushInterval / FacilityMath.TicksPerSecond / GasTankMath.CellColumnMetres / n;
            float gasCelsius = ext.steamCelsius;
            float steamHpa = PlantGasExchange.SaturationHpa(gasCelsius);
            float mistHpaCell = cellVolumes * GasTankMath.CellColumnMetres * ext.steamMistGramsPerCubicMetre / 1000f * WaterMath.HpaCellPerKg(gasCelsius);
            for (int i = 0; i < n; i++)
            {
                IntVec3 c = cells[i];
                float hpa = Mathf.Max(10f, GasTankMath.StoredKPa(map, c) * 10f);
                float vaporShare = Mathf.Min(0.95f, steamHpa / hpa);
                AtmosphereInterface.AddVolumeSourceAtTemperature(map, c, cellVolumes * (1f - vaporShare), 21f, gasCelsius);
                AtmosphereInterface.AddMoistureDelta(map, c, cellVolumes * vaporShare * hpa);
                AtmosphereInterface.AddMistDelta(map, c, mistHpaCell);
            }
            return true;
        }
    }

    public static class WindTurbineAtmosphere
    {
        private const int ChecksPerHour = 10;
        internal const float OutputFactor = 0.4f;
        internal const float RotorLagTicks = 215f;

        public static float PowerFor(CompPowerPlantWind comp, float adaptedSum)
        {
            AO_FacilityExtension ext = AO_FacilityExtension.For(comp.parent.def);
            int cells = Mathf.Max(1, comp.parent.def.size.Area);
            return -comp.Props.PowerConsumption * OutputFactor * adaptedSum / (cells * Mathf.Max(0.1f, ext.turbineReferenceSpeed));
        }

        public static float Sum(ThingWithComps turbine)
        {
            Map map = turbine.Map;
            IntVec3 axis = turbine.Rotation.FacingCell;
            float s = 0f;
            foreach (IntVec3 c in turbine.OccupiedRect())
            {
                Vector2 v;
                if (!c.InBounds(map) || !AtmosphereInterface.TryGetWind(map, c, out v)) continue;
                s += FacilityMath.Density(map, c, turbine) / FacilityMath.StandardDensity * Mathf.Abs(v.x * axis.x + v.y * axis.z);
            }
            return s;
        }

        public static float Update(CompPowerPlantWind comp, AtmosphereMapComponent atmosphere, CompTurbineRotor rotor)
        {
            ThingWithComps parent = comp.parent;
            AO_FacilityExtension ext = AO_FacilityExtension.For(parent.def);
            int cells = Mathf.Max(1, parent.def.size.Area);
            float s = Sum(parent);
            if (rotor != null) rotor.SetTarget(s);
            float power = PowerFor(comp, s);
            float k = s / (cells * Mathf.Max(0.1f, ext.turbineSafeSpeed)) - 1f;
            float chance = Mathf.Clamp01(k);
            atmosphere.SetFacilityRisk(parent, k > 0f ? 1f - Mathf.Pow(1f - chance, ChecksPerHour) : 0f);
            if (k > 0f)
            {
                CompBreakdownable breakdown = parent.GetComp<CompBreakdownable>();
                if (breakdown != null && !breakdown.BrokenDown && Rand.Chance(chance)) breakdown.DoBreakdown();
                if (!parent.Destroyed)
                    parent.TakeDamage(new DamageInfo(DamageDefOf.Deterioration, 0.05f * parent.MaxHitPoints * k));
            }
            return power;
        }
    }
}

namespace AtmosphereOverhaul.Patches
{
    using AtmosphereOverhaul.Buildings;

    [HarmonyPatch(typeof(Building_Heater), nameof(Building_Heater.TickRare))]
    internal static class Building_Heater_TickRare_FacilityPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Building_Heater __instance) => FacilityPatchUtility.RunTempControl(__instance);
    }

    [HarmonyPatch(typeof(Building_Cooler), nameof(Building_Cooler.TickRare))]
    internal static class Building_Cooler_TickRare_FacilityPatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Building_Cooler __instance) => FacilityPatchUtility.RunTempControl(__instance);
    }

    internal static class FacilityPatchUtility
    {
        public static bool RunTempControl(Building_TempControl b)
        {
            if (b == null || !b.Spawned || FacilityMath.Atmosphere(b) == null) return true;
            CompTempControlAtmosphere comp = b.GetComp<CompTempControlAtmosphere>();
            if (comp == null) return true;
            comp.Run(b);
            return false;
        }
    }

    [HarmonyPatch(typeof(IntermittentSteamSprayer), nameof(IntermittentSteamSprayer.SteamSprayerTick))]
    internal static class IntermittentSteamSprayer_SteamPatch
    {
        private static readonly MethodInfo VanillaPushHeat = AccessTools.Method(typeof(GenTemperature), nameof(GenTemperature.PushHeat),
            new[] { typeof(Thing), typeof(float) });
        private static readonly MethodInfo Routed = AccessTools.Method(typeof(SteamGeyserRelease), nameof(SteamGeyserRelease.PushHeat));

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            bool replaced = false;
            foreach (CodeInstruction instruction in instructions)
            {
                if (VanillaPushHeat != null && instruction.Calls(VanillaPushHeat))
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call, Routed) { labels = instruction.labels, blocks = instruction.blocks };
                    continue;
                }
                yield return instruction;
            }
            if (!replaced) Log.Warning("[AtmosphereOverhaul] Steam geyser: PushHeat call not found; geysers keep vanilla heat.");
        }
    }

    [HarmonyPatch(typeof(CompPowerPlantWind), "RecalculateBlockages")]
    internal static class CompPowerPlantWind_RecalculateBlockages_Patch
    {
        private static readonly AccessTools.FieldRef<CompPowerPlantWind, List<IntVec3>> BlockedCells =
            AccessTools.FieldRefAccess<CompPowerPlantWind, List<IntVec3>>("windPathBlockedCells");
        private static readonly AccessTools.FieldRef<CompPowerPlantWind, List<Thing>> BlockedThings =
            AccessTools.FieldRefAccess<CompPowerPlantWind, List<Thing>>("windPathBlockedByThings");
        private static readonly AccessTools.FieldRef<CompPowerPlantWind, bool> InOrbit =
            AccessTools.FieldRefAccess<CompPowerPlantWind, bool>("blockedDueToInOrbit");

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(CompPowerPlantWind __instance)
        {
            if (FacilityMath.Atmosphere(__instance.parent) == null) return true;
            BlockedCells(__instance).Clear();
            BlockedThings(__instance).Clear();
            InOrbit(__instance) = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(CompPowerPlantWind), "get_PowerPercent")]
    internal static class CompPowerPlantWind_PowerPercent_Patch
    {
        public static void Postfix(CompPowerPlantWind __instance, ref float __result)
        {
            if (FacilityMath.Atmosphere(__instance.parent) == null) return;
            __result /= WindTurbineAtmosphere.OutputFactor;
        }
    }

    [HarmonyPatch(typeof(CompPowerPlantWind), nameof(CompPowerPlantWind.CompTick))]
    internal static class CompPowerPlantWind_CompTick_Patch
    {
        private static readonly AccessTools.FieldRef<CompPowerPlantWind, int> SinceUpdate =
            AccessTools.FieldRefAccess<CompPowerPlantWind, int>("ticksSinceWeatherUpdate");
        private static readonly AccessTools.FieldRef<CompPowerPlantWind, float> Cached =
            AccessTools.FieldRefAccess<CompPowerPlantWind, float>("cachedPowerOutput");

        public static void Postfix(CompPowerPlantWind __instance)
        {
            if (!__instance.PowerOn) return;
            AtmosphereMapComponent atmosphere = FacilityMath.Atmosphere(__instance.parent);
            if (atmosphere == null) return;
            CompTurbineRotor rotor = __instance.parent.GetComp<CompTurbineRotor>();
            float instant = SinceUpdate(__instance) == 0 ? WindTurbineAtmosphere.Update(__instance, atmosphere, rotor) : -1f;
            if (rotor == null)
            {
                if (instant >= 0f) Cached(__instance) = instant;
                return;
            }
            rotor.Step();
            Cached(__instance) = WindTurbineAtmosphere.PowerFor(__instance, rotor.Adapted);
        }
    }
}
