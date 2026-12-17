using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

        public delegate void AtmosphereStepHandler(Map map, int gameTick, int elapsedTicks);

        public struct AtmosphereFieldView
    {
        private readonly LocalAtmosphereEngine engine;
        private readonly float[] temperature, relativeHumidity, vapor, mist, velocityX, velocityZ, ground, obstacle, roof;
        private readonly byte[] oxygen;

        internal AtmosphereFieldView(LocalAtmosphereEngine engine)
        {
            this.engine = engine;
            temperature = engine.Temperature.Snapshot;
            relativeHumidity = engine.RelativeHumidity.Snapshot;
            vapor = engine.Moisture.Snapshot;
            mist = engine.Mist.Snapshot;
            velocityX = engine.VelocityX.Snapshot;
            velocityZ = engine.VelocityZ.Snapshot;
            ground = engine.GroundTemperatureSnapshot;
            obstacle = engine.ObstacleMask;
            roof = engine.RoofMask;
            oxygen = engine.Oxygen.Snapshot;
        }

        public bool IsValid { get { return engine != null; } }
        public int Width { get { return engine.Width; } }
        public int Height { get { return engine.Height; } }
        public int Size { get { return engine.Size; } }

        public int IndexOf(IntVec3 cell) { return cell.z * engine.Width + cell.x; }

                public float Temperature(int index) { return temperature[index]; }
                public float GroundTemperature(int index) { return ground[index]; }
                public float RelativeHumidity(int index) { return relativeHumidity[index]; }
                public float Vapor(int index) { return vapor[index]; }
                public float Mist(int index) { return mist[index]; }
                public byte OxygenPercent(int index) { return oxygen[index]; }
                public Vector2 Wind(int index) { return new Vector2(velocityX[index], velocityZ[index]); }
                public float PressurePascals(int index) { return Mathf.Max(0f, engine.AmbientSurfacePressurePa + engine.StoredPressureAt(index)); }
                public bool IsAir(int index) { return obstacle[index] > 0f; }
                public bool IsRoofed(int index) { return roof[index] > 0.5f; }
    }

        public struct AtmosphereTempControlRequest
    {
                public float TargetCelsius;
                public float OutputScale;
                public float WindScale;
                public AtmosphereTempControlMode Mode;
                public bool SkipOutput;
                public bool ManagePower;
    }

    public enum AtmosphereTempControlMode { Auto, Heat, Cool, Off }

        public struct AtmosphereTempControlResult
    {
                public bool Ran;
        public bool Cooling;
                public float Drive;
                public float Efficiency;
                public float OutletCelsius;
                public float AimCelsius;
                public float RoomRateKelvinPerTick;
                public float CondensedKg;
    }

        public interface IAtmosphereTempControlHook
    {
        void BeforeRun(Building_TempControl building, ref AtmosphereTempControlRequest request);
        void AfterRun(Building_TempControl building, ref AtmosphereTempControlResult result);
    }

        public interface IAtmosphereShield
    {
        bool Covers(Map map, IntVec3 cell);
    }

        public interface IAtmospherePawnAirProvider
    {
        bool TryGetAir(Pawn pawn, out float pressureHpa, out float oxygenHpa);
    }

        public struct AtmosphereRegionSpec
    {
                public bool Isolated;
                public bool SealSky;
                public float TemperatureCelsius;
        public float RelativeHumidity;
        public float OxygenPercent;
        public float PressurePascals;
        public bool HoldStill;

                public static AtmosphereRegionSpec None
        {
            get
            {
                return new AtmosphereRegionSpec
                {
                    TemperatureCelsius = float.NaN, RelativeHumidity = float.NaN, OxygenPercent = float.NaN, PressurePascals = float.NaN
                };
            }
        }
    }

    public struct AtmosphereRegionHandle
    {
        public readonly int MapId;
        public readonly int Id;
        public AtmosphereRegionHandle(int mapId, int id) { MapId = mapId; Id = id; }
        public bool IsValid { get { return Id != 0; } }
        public static readonly AtmosphereRegionHandle Invalid = new AtmosphereRegionHandle(0, 0);
    }

    public static partial class AtmosphereInterface
    {

                public static bool HasAtmosphere(Map map)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && c.EngineWidth > 0;
        }

                public static int SimulationIntervalTicks { get { return AtmosphereOverhaulSettings.SimulationIntervalTicks; } }

                public static bool TryGetAmbientPressurePascals(Map map, out float pascals)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null) { pascals = 0f; return false; }
            pascals = c.AmbientSurfacePressurePa;
            return true;
        }

                public static float VaporCapacity(Map map, float celsius)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereSettings s = c != null ? c.Settings : null;
            return s != null ? AtmosphereThermodynamicKernel.VaporCapacity(celsius, s) : 0f;
        }

                public static float VaporUnitsPerKilogram(float celsius) { return WaterMath.HpaCellPerKg(celsius); }

                public static float LatentHeatKelvinPerVaporUnit(Map map)
        {
            return FacilityMath.Latent(Component(map));
        }

                public static bool TryGetFieldView(Map map, out AtmosphereFieldView view)
        {
            AtmosphereMapComponent c = Component(map);
            LocalAtmosphereEngine e = c != null ? c.Engine : null;
            if (e == null || e.Temperature == null) { view = default(AtmosphereFieldView); return false; }
            view = new AtmosphereFieldView(e);
            return true;
        }

                public static event AtmosphereStepHandler StepPreparing;

                public static event AtmosphereStepHandler StepApplied;

        internal static void RaiseStepPreparing(Map map, int tick, int elapsed) { Raise(StepPreparing, map, tick, elapsed, "StepPreparing"); }
        internal static void RaiseStepApplied(Map map, int tick, int elapsed) { Raise(StepApplied, map, tick, elapsed, "StepApplied"); }

        private static readonly HashSet<Delegate> FailedHandlers = new HashSet<Delegate>();

        private static void Raise(AtmosphereStepHandler handlers, Map map, int tick, int elapsed, string name)
        {
            if (handlers == null) return;
            Delegate[] list = handlers.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try { ((AtmosphereStepHandler)list[i])(map, tick, elapsed); }
                catch (Exception e)
                {

                    if (FailedHandlers.Add(list[i]))
                        Log.Error("[AtmosphereOverhaul] " + name + " handler " + list[i].Method.DeclaringType + "." + list[i].Method.Name + " failed: " + e);
                }
            }
        }

        private static readonly ConditionalWeakTable<Thing, Dictionary<string, AtmosphereSourceHandle>> SourceKeys =
            new ConditionalWeakTable<Thing, Dictionary<string, AtmosphereSourceHandle>>();

                public static bool SetContinuousSource(Map map, Thing owner, string key, IntVec3 cell, AtmosphereSourceRates rates)
        {
            if (owner == null || string.IsNullOrEmpty(key) || map == null) return false;
            Dictionary<string, AtmosphereSourceHandle> keys = SourceKeys.GetOrCreateValue(owner);
            AtmosphereSourceHandle h;
            if (keys.TryGetValue(key, out h) && UpdateContinuousSource(map, owner, h, cell, rates)) return true;
            h = RegisterContinuousSource(map, owner, key, cell, rates);
            if (!h.IsValid) { keys.Remove(key); return false; }
            keys[key] = h;
            return true;
        }

                public static int ZeroContinuousSourcesWithPrefix(Map map, Thing owner, string keyPrefix)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && owner != null && keyPrefix != null ? c.ZeroContinuousSourcesWithPrefix(owner, keyPrefix) : 0;
        }

                public static int RemoveContinuousSourcesWithPrefix(Map map, Thing owner, string keyPrefix)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null || owner == null || keyPrefix == null) return 0;
            Dictionary<string, AtmosphereSourceHandle> keys;
            if (SourceKeys.TryGetValue(owner, out keys))
            {
                List<string> drop = null;
                foreach (string k in keys.Keys) if (k.StartsWith(keyPrefix, StringComparison.Ordinal)) (drop ?? (drop = new List<string>())).Add(k);
                if (drop != null) for (int i = 0; i < drop.Count; i++) keys.Remove(drop[i]);
            }
            return c.RemoveContinuousSourcesWithPrefix(owner, keyPrefix);
        }

                public static bool PushHeat(Map map, IntVec3 cell, float energy)
        {
            if (!IsFinite(energy) || energy == 0f) return false;
            AtmosphereMapComponent c = Component(map);
            return c != null && c.PushHeat(cell, energy);
        }

                public static int AddTemperatureDeltas(Map map, int[] cellIndices, float[] deltas, int count)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null || cellIndices == null || deltas == null) return 0;
            return c.EnqueueTemperatureExternalDeltas(cellIndices, deltas, Mathf.Min(count, Mathf.Min(cellIndices.Length, deltas.Length)));
        }

                public static int AddMoistureDeltas(Map map, int[] cellIndices, float[] deltas, int count)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null || cellIndices == null || deltas == null) return 0;
            return c.EnqueueMoistureExternalDeltas(cellIndices, deltas, Mathf.Min(count, Mathf.Min(cellIndices.Length, deltas.Length)));
        }

                public static float EmitCondensate(Thing building, float poolKg)
        {
            if (building == null || !building.Spawned || !IsFinite(poolKg) || poolKg <= 0f) return poolKg;
            WaterMath.EmitWater(building, ref poolKg);
            return poolKg;
        }

                public static void InvalidateMapMasks(Map map)
        {
            AtmosphereMapComponent c = map != null ? map.GetComponent<AtmosphereMapComponent>() : null;
            if (c != null) c.MarkCachedMapDataDirty();
        }

                public static void RegisterTempControlHook(ThingDef def, IAtmosphereTempControlHook hook) { TempControlHooks.Register(def, null, hook); }

                public static void RegisterTempControlHook(Type buildingClass, IAtmosphereTempControlHook hook) { TempControlHooks.Register(null, buildingClass, hook); }

        public static void UnregisterTempControlHook(IAtmosphereTempControlHook hook) { TempControlHooks.Unregister(hook); }

        private static IAtmosphereShield[] shields = new IAtmosphereShield[0];
        private static IAtmospherePawnAirProvider[] pawnAirProviders = new IAtmospherePawnAirProvider[0];

        public static void RegisterShield(IAtmosphereShield shield) { if (shield != null) shields = Add(shields, shield); }
        public static void UnregisterShield(IAtmosphereShield shield) { shields = Remove(shields, shield); }

                public static bool IsShielded(Map map, IntVec3 cell)
        {
            IAtmosphereShield[] list = shields;
            if (list.Length == 0 || map == null) return false;
            for (int i = 0; i < list.Length; i++)
            {
                try { if (list[i].Covers(map, cell)) return true; }
                catch (Exception e) { Log.ErrorOnce("[AtmosphereOverhaul] Shield " + list[i].GetType() + " failed: " + e, list[i].GetHashCode() ^ 0x5a17); }
            }
            return false;
        }

        internal static bool AnyShields { get { return shields.Length > 0; } }

        public static void RegisterPawnAirProvider(IAtmospherePawnAirProvider provider) { if (provider != null) pawnAirProviders = Add(pawnAirProviders, provider); }
        public static void UnregisterPawnAirProvider(IAtmospherePawnAirProvider provider) { pawnAirProviders = Remove(pawnAirProviders, provider); }

        internal static bool TryProvidedPawnAir(Pawn pawn, out float pressureHpa, out float oxygenHpa)
        {
            IAtmospherePawnAirProvider[] list = pawnAirProviders;
            for (int i = 0; i < list.Length; i++)
            {
                try { if (list[i].TryGetAir(pawn, out pressureHpa, out oxygenHpa)) return true; }
                catch (Exception e) { Log.ErrorOnce("[AtmosphereOverhaul] Pawn air provider " + list[i].GetType() + " failed: " + e, list[i].GetHashCode() ^ 0x2b31); }
            }
            pressureHpa = oxygenHpa = 0f;
            return false;
        }

        internal static bool AnyPawnAirProviders { get { return pawnAirProviders.Length > 0; } }

        private static T[] Add<T>(T[] list, T item) where T : class
        {
            for (int i = 0; i < list.Length; i++) if (ReferenceEquals(list[i], item)) return list;
            var next = new T[list.Length + 1];
            Array.Copy(list, next, list.Length);
            next[list.Length] = item;
            return next;
        }

        private static T[] Remove<T>(T[] list, T item) where T : class
        {
            int at = -1;
            for (int i = 0; i < list.Length; i++) if (ReferenceEquals(list[i], item)) { at = i; break; }
            if (at < 0) return list;
            var next = new T[list.Length - 1];
            if (at > 0) Array.Copy(list, 0, next, 0, at);
            if (at < list.Length - 1) Array.Copy(list, at + 1, next, at, list.Length - at - 1);
            return next;
        }

                public static AtmosphereRegionHandle RegisterRegion(Map map, Thing owner, IEnumerable<IntVec3> cells, AtmosphereRegionSpec spec)
        {
            AtmosphereMapComponent c = Component(map);
            if (c == null || owner == null || cells == null) return AtmosphereRegionHandle.Invalid;
            int id = c.RegisterRegion(owner, cells, spec);
            return id != 0 ? new AtmosphereRegionHandle(map.uniqueID, id) : AtmosphereRegionHandle.Invalid;
        }

                public static bool UpdateRegion(Map map, AtmosphereRegionHandle handle, IEnumerable<IntVec3> cells, AtmosphereRegionSpec spec)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && handle.IsValid && handle.MapId == map.uniqueID && c.UpdateRegion(handle.Id, cells, spec);
        }

        public static bool UnregisterRegion(Map map, AtmosphereRegionHandle handle)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && handle.IsValid && handle.MapId == map.uniqueID && c.UnregisterRegion(handle.Id);
        }

        public static int UnregisterRegions(Map map, Thing owner)
        {
            AtmosphereMapComponent c = Component(map);
            return c != null && owner != null ? c.UnregisterRegions(owner) : 0;
        }
    }

        internal static class TempControlHooks
    {
        private struct Entry { public ThingDef Def; public Type Class; public IAtmosphereTempControlHook Hook; }
        private static readonly List<Entry> Entries = new List<Entry>();
        private static readonly Dictionary<ThingDef, IAtmosphereTempControlHook[]> ByDef = new Dictionary<ThingDef, IAtmosphereTempControlHook[]>();
        internal static int Version;
        internal static readonly IAtmosphereTempControlHook[] Empty = new IAtmosphereTempControlHook[0];

        internal static void Register(ThingDef def, Type cls, IAtmosphereTempControlHook hook)
        {
            if (hook == null || (def == null && cls == null)) return;
            Entries.Add(new Entry { Def = def, Class = cls, Hook = hook });
            ByDef.Clear();
            Version++;
        }

        internal static void Unregister(IAtmosphereTempControlHook hook)
        {
            if (Entries.RemoveAll(e => ReferenceEquals(e.Hook, hook)) > 0) { ByDef.Clear(); Version++; }
        }

                internal static IAtmosphereTempControlHook[] Resolve(ThingWithComps building)
        {
            var list = new List<IAtmosphereTempControlHook>();
            IAtmosphereTempControlHook[] registered;
            if (!ByDef.TryGetValue(building.def, out registered))
            {
                var found = new List<IAtmosphereTempControlHook>();
                for (int i = 0; i < Entries.Count; i++)
                {
                    Entry e = Entries[i];
                    if (e.Def == building.def || (e.Class != null && building.def.thingClass != null && e.Class.IsAssignableFrom(building.def.thingClass)))
                        found.Add(e.Hook);
                }
                registered = found.Count > 0 ? found.ToArray() : Empty;
                ByDef[building.def] = registered;
            }
            list.AddRange(registered);
            if (building is IAtmosphereTempControlHook own) list.Add(own);
            List<ThingComp> comps = building.AllComps;
            for (int i = 0; i < comps.Count; i++) if (comps[i] is IAtmosphereTempControlHook c) list.Add(c);
            return list.Count > 0 ? list.ToArray() : Empty;
        }
    }
}
