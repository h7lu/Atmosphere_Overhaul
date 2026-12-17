using System;
using System.Collections.Generic;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.Simulation.Global;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Patches;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace AtmosphereOverhaul.RimWorld
{
        public sealed partial class AtmosphereMapComponent
    {
        private struct BeamSource { public int StartTick, Duration; public IntVec3 Center; }

        private readonly Dictionary<Thing, VortexForcing> vortexSources = new Dictionary<Thing, VortexForcing>();
        private readonly Dictionary<Thing, BeamSource> beamSources = new Dictionary<Thing, BeamSource>();
        private readonly List<Thing> forcingScratch = new List<Thing>();
        private VortexForcing[] preparedVortices = new VortexForcing[0];
        private BeamForcing[] preparedBeams = new BeamForcing[0];
        private int preparedVortexCount, preparedBeamCount;

        internal bool HasEngine => engine != null;

                internal int tornadoDueTick = -1;

        private readonly List<Buildings.CompVentShaft> shaftSources = new List<Buildings.CompVentShaft>();
        private ShaftForcing[] preparedShafts = new ShaftForcing[0];
        private int preparedShaftCount;

        internal void RegisterShaft(Buildings.CompVentShaft shaft) { if (shaft != null && !shaftSources.Contains(shaft)) shaftSources.Add(shaft); }
        internal void DeregisterShaft(Buildings.CompVentShaft shaft) { shaftSources.Remove(shaft); }

                internal bool VentShaftGas(List<int> cells, float share) { return gasManager != null && gasManager.VentGasAt(cells, share); }

        internal void SetVortex(Thing owner, VortexForcing forcing) { if (owner != null) vortexSources[owner] = forcing; }
        internal void RemoveVortex(Thing owner) { if (owner != null) vortexSources.Remove(owner); }

                internal void StartBeam(Thing beam, int durationTicks)
        {
            if (beam == null || engine == null) return;
            beamSources[beam] = new BeamSource { StartTick = Find.TickManager.TicksGame, Duration = Mathf.Max(60, durationTicks), Center = beam.Position };
            var cells = new List<IntVec3>();
            foreach (IntVec3 c in GenRadial.RadialCellsAround(beam.Position, BeamBurnRadius, true))
                if (c.InBounds(map)) cells.Add(c);
            TryQueueExplosionAtmosphere(beam.Position, BeamBurnRadius, DamageDefOf.Bomb, BeamBlastDamage, cells);
        }

        internal const float BeamCoreRadius = 4f, BeamBurnRadius = 15f;
        private const float BeamCoreCelsius = 3000f, BeamEdgeCelsius = 1000f, BeamGroundCelsius = 1500f, BeamUpdraftWind = 90f;
        private const int BeamOnsetTicks = 60, BeamBlastDamage = 1000;

                private void PrepareLocalForcings(int currentTick)
        {
            forcingScratch.Clear();
            foreach (KeyValuePair<Thing, VortexForcing> pair in vortexSources)
                if (pair.Key.Destroyed || !pair.Key.Spawned || pair.Key.Map != map) forcingScratch.Add(pair.Key);
            for (int i = 0; i < forcingScratch.Count; i++) vortexSources.Remove(forcingScratch[i]);
            forcingScratch.Clear();
            foreach (KeyValuePair<Thing, BeamSource> pair in beamSources)
                if (pair.Key.Destroyed || currentTick >= pair.Value.StartTick + pair.Value.Duration) forcingScratch.Add(pair.Key);
            for (int i = 0; i < forcingScratch.Count; i++) beamSources.Remove(forcingScratch[i]);
            forcingScratch.Clear();

            if (preparedVortices.Length < vortexSources.Count) preparedVortices = new VortexForcing[vortexSources.Count];
            preparedVortexCount = 0;
            foreach (KeyValuePair<Thing, VortexForcing> pair in vortexSources) preparedVortices[preparedVortexCount++] = pair.Value;

            if (preparedShafts.Length < shaftSources.Count) preparedShafts = new ShaftForcing[shaftSources.Count];
            preparedShaftCount = 0;
            for (int i = 0; i < shaftSources.Count; i++)
            {
                Buildings.CompVentShaft shaft = shaftSources[i];
                if (shaft == null || !shaft.parent.Spawned || shaft.parent.Map != map || shaft.Closed) continue;
                preparedShafts[preparedShaftCount++] = shaft.Forcing;
            }

#if RW17
            // A Recovery cut never applies held tornado or beam forcing.
            if (recovery != null) { preparedVortexCount = 0; preparedBeamCount = 0; return; }
#endif
            if (preparedBeams.Length < beamSources.Count) preparedBeams = new BeamForcing[beamSources.Count];
            preparedBeamCount = 0;
            foreach (KeyValuePair<Thing, BeamSource> pair in beamSources)
            {
                BeamSource b = pair.Value;
                preparedBeams[preparedBeamCount++] = new BeamForcing
                {
                    X = b.Center.x, Z = b.Center.z, CoreRadius = BeamCoreRadius, BurnRadius = BeamBurnRadius,
                    CoreCelsius = BeamCoreCelsius, EdgeCelsius = BeamEdgeCelsius, GroundCelsius = BeamGroundCelsius,
                    UpdraftWind = BeamUpdraftWind, AgeTicks = currentTick - b.StartTick, OnsetTicks = BeamOnsetTicks
                };
            }
        }

                internal bool TryTornadoOverRoof(int index, float density, out float windSq, out float outsideDpPa)
        {
            windSq = 0f; outsideDpPa = 0f;
            if (vortexSources.Count == 0 || engine == null) return false;
            int x = index % engine.Width, z = index / engine.Width;
            bool any = false;
            foreach (KeyValuePair<Thing, VortexForcing> pair in vortexSources)
            {
                VortexForcing v = pair.Value;
                float dx = x - v.X, dz = z - v.Z;
                if (dx * dx + dz * dz > v.SinkRadius * v.SinkRadius) continue;
                LocalForcing.VortexAt(v, x, z, density, out float vx, out float vz, out float dp);
                float sq = vx * vx + vz * vz;
                if (sq > windSq) windSq = sq;
                if (dp < outsideDpPa) outsideDpPa = dp;
                any = true;
            }
            return any;
        }

        private void TickLocalForcings()
        {
            if (map.IsHashIntervalTick(GenDate.TicksPerHour)) TornadoGenesis.HourlyCheck(map, this);
        }
    }

        internal static class GroundLight
    {
        public const float MaxCloudDimming = 0.4f;
        private static readonly Dictionary<int, KeyValuePair<int, float>> cache = new Dictionary<int, KeyValuePair<int, float>>();

        public static bool TryCloudFactor(Map map, out float factor)
        {
            factor = 1f;
            if (map == null || !map.Tile.Valid || map.Biome == null || map.Biome.inVacuum || map.IsPocketMap) return false;
            GlobalAtmosphereWorldComponent world = GlobalAtmosphereWorldComponent.Current;
            GlobalAtmosphereFrame frame = world != null && world.Reader != null ? world.Reader.PublishedFrame : null;
            if (frame == null || frame.LayerCloudWater == null) return false;
            if (cache.TryGetValue(map.uniqueID, out KeyValuePair<int, float> hit) && hit.Key == frame.FrameTick) { factor = hit.Value; return true; }
            int tile = map.Tile.tileId, n = frame.TileCount;
            if (tile < 0 || tile >= n) return false;
            float shade = 0f;
            for (int layer = 0; layer < 8; layer++)
            {
                float water = GlobalQuantization.DecodeCloudWaterMillimeters(frame.LayerCloudWater[layer * n + tile]);
                shade += 0.2f * (1f - Mathf.Exp(-water / 0.1f));
            }
            factor = 1f - MaxCloudDimming * Mathf.Clamp01(shade);
            cache[map.uniqueID] = new KeyValuePair<int, float>(frame.FrameTick, factor);
            return true;
        }
    }

    [HarmonyPatch(typeof(SkyManager), "CurrentSkyTarget")]
    internal static class SkyManager_CurrentSkyTarget_GroundLightPatch
    {
        private static readonly AccessTools.FieldRef<SkyManager, Map> MapField = AccessTools.FieldRefAccess<SkyManager, Map>("map");

        public static void Postfix(SkyManager __instance, ref SkyTarget __result)
        {
            Map map = MapField(__instance);
            if (map == null || map.Biome == null || map.Biome.disableSkyLighting) return;
            if (!GroundLight.TryCloudFactor(map, out float f) || f >= 0.9999f) return;
            __result.glow *= f;
            Color sky = __result.colors.sky;
            __result.colors.sky = new Color(sky.r * f, sky.g * f, sky.b * f, sky.a);
        }
    }

    public sealed class CompProperties_AtmosphereTornado : CompProperties
    {
        public float coreRadius = 4f, ringRadius = 15f, sinkRadius = 60f, maxWind = 95f, inflowPeak = 48f, inflowPeakRadius = 6f, outerDropPa = 4000f;

        public float steeringFactor = 0.3f, minSpeed = 1.5f, maxSpeed = 5f;
                public float renderScale = 6f;
        public IntRange matureTicks = new IntRange(3000, 12000);
        public int rampTicks = 300, decayTicks = 600;
        public CompProperties_AtmosphereTornado() { compClass = typeof(CompAtmosphereTornado); }
    }

        public sealed class CompAtmosphereTornado : ThingComp
    {
        public int ageTicks;
        public int lifeTicks = -1;
        public float wanderDegrees;
        public bool natural;
        private float velX, velZ;
        private int velTick = -99999;

        private static readonly AccessTools.FieldRef<Tornado, Vector2> RealPosition = AccessTools.FieldRefAccess<Tornado, Vector2>("realPosition");
        private static readonly AccessTools.FieldRef<Tornado, int> LeftFadeOut = AccessTools.FieldRefAccess<Tornado, int>("leftFadeOutTicks");
        private static readonly AccessTools.FieldRef<Tornado, Sustainer> SustainerField = AccessTools.FieldRefAccess<Tornado, Sustainer>("sustainer");
        private static readonly Action<Tornado> UpdateSustainerVolume = AccessTools.MethodDelegate<Action<Tornado>>(AccessTools.Method(typeof(Tornado), "UpdateSustainerVolume"));
        private static readonly Action<Tornado> CreateSustainer = AccessTools.MethodDelegate<Action<Tornado>>(AccessTools.Method(typeof(Tornado), "CreateSustainer"));
        private static readonly Func<Tornado, float> FadeInOut = AccessTools.MethodDelegate<Func<Tornado, float>>(AccessTools.PropertyGetter(typeof(Tornado), "FadeInOutFactor"));

        public CompProperties_AtmosphereTornado Props => (CompProperties_AtmosphereTornado)props;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref ageTicks, "aoAgeTicks", 0);
            Scribe_Values.Look(ref lifeTicks, "aoLifeTicks", -1);
            Scribe_Values.Look(ref wanderDegrees, "aoWander", 0f);
            Scribe_Values.Look(ref natural, "aoNatural", false);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            map?.GetComponent<AtmosphereMapComponent>()?.RemoveVortex(parent);
        }

                public void TickTornado(Tornado t, AtmosphereMapComponent atmosphere)
        {
            Map map = t.Map;
            Sustainer sustainer = SustainerField(t);
            if (sustainer == null) CreateSustainer(t);
            SustainerField(t)?.Maintain();
            UpdateSustainerVolume(t);
            float fade = FadeInOut(t);
            CompWindSource wind = t.GetComp<CompWindSource>();
            if (wind != null) wind.wind = 5f * fade;

            int left = LeftFadeOut(t);
            if (left > 0)
            {
                LeftFadeOut(t) = left - 1;
                if (left - 1 == 0) { atmosphere.RemoveVortex(t); t.Destroy(); return; }
                Register(t, atmosphere, Strength() * fade);
                return;
            }
            if (lifeTicks < 0) lifeTicks = Props.rampTicks + Props.matureTicks.RandomInRange + Props.decayTicks;
            ageTicks++;
            if (ageTicks >= lifeTicks)
            {
                LeftFadeOut(t) = 120;
                Messages.Message("MessageTornadoDissipated".Translate(), new TargetInfo(t.Position, map), MessageTypeDefOf.PositiveEvent);
            }

            if (Find.TickManager.TicksGame - velTick >= 250) UpdateVelocity(map);
            wanderDegrees = Mathf.Clamp(wanderDegrees + Rand.Range(-0.6f, 0.6f), -40f, 40f);
            float a = wanderDegrees * Mathf.Deg2Rad, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
            Vector2 pos = RealPosition(t) + new Vector2(velX * cos - velZ * sin, velX * sin + velZ * cos) / 60f;
            IntVec3 cell = new Vector3(pos.x, 0f, pos.y).ToIntVec3();
            if (!cell.InBounds(map))
            {
                LeftFadeOut(t) = 120;
                Messages.Message("MessageTornadoLeftMap".Translate(), new TargetInfo(t.Position, map), MessageTypeDefOf.PositiveEvent);
                return;
            }
            RealPosition(t) = pos;
            if (t.Position != cell) t.Position = cell;
            Register(t, atmosphere, Strength() * fade);
            if (t.IsHashIntervalTick(4))
            {
                float g = Rand.Range(0.6f, 1f);
                Vector3 puff = new Vector3(pos.x, AltitudeLayer.MoteOverhead.AltitudeFor(), pos.y);
                float scale = Props.renderScale;
                FleckMaker.ThrowTornadoDustPuff(puff + Vector3Utility.RandomHorizontalOffset((1.5f + 3f * Strength()) * scale), map, Rand.Range(1.5f, 3f) * scale, new Color(g, g, g));
            }
        }

                private float Strength()
        {
            if (lifeTicks < 0) return 0.3f;
            float ramp = 0.3f + 0.7f * Mathf.Clamp01(ageTicks / (float)Mathf.Max(1, Props.rampTicks));
            float decay = Mathf.Clamp01((lifeTicks - ageTicks) / (float)Mathf.Max(1, Props.decayTicks));
            return Mathf.Min(ramp, decay);
        }

        private void Register(Tornado t, AtmosphereMapComponent atmosphere, float strength)
        {
            Vector2 p = RealPosition(t);
            float latitude = t.Map.Tile.Valid ? Find.WorldGrid.LongLatOf(t.Map.Tile).y : 45f;
            atmosphere.SetVortex(t, new VortexForcing
            {
                X = p.x - 0.5f, Z = p.y - 0.5f, CoreRadius = Props.coreRadius, RingRadius = Props.ringRadius, SinkRadius = Props.sinkRadius,
                MaxWind = Props.maxWind, InflowPeak = Props.inflowPeak, InflowPeakRadius = Props.inflowPeakRadius, OuterDropPa = Props.outerDropPa,
                Strength = Mathf.Clamp01(strength), Spin = latitude >= 0f ? 1f : -1f
            });
        }

        private void UpdateVelocity(Map map)
        {
            velTick = Find.TickManager.TicksGame;
            Vector2 steer;
            if (!TornadoGenesis.TrySteering(map, out steer))
            {
                if (velX == 0f && velZ == 0f) { float d = Rand.Range(0f, 360f) * Mathf.Deg2Rad; velX = Mathf.Cos(d) * 1.7f; velZ = Mathf.Sin(d) * 1.7f; }
                return;
            }
            steer *= Props.steeringFactor;
            float speed = steer.magnitude;
            if (speed < 1e-3f) steer = new Vector2(Props.minSpeed, 0f);
            else steer *= Mathf.Clamp(speed, Props.minSpeed, Props.maxSpeed) / speed;
            velX = steer.x; velZ = steer.y;
        }
    }

        [HarmonyPatch(typeof(Tornado), "DrawAt")]
    internal static class Tornado_DrawAt_ScalePatch
    {
        private static readonly AccessTools.FieldRef<Tornado, Vector2> RealPosition = AccessTools.FieldRefAccess<Tornado, Vector2>("realPosition");
        private static readonly Func<Tornado, float> FadeInOut = AccessTools.MethodDelegate<Func<Tornado, float>>(AccessTools.PropertyGetter(typeof(Tornado), "FadeInOutFactor"));
        private static readonly Material TornadoMaterial = (Material)AccessTools.Field(typeof(Tornado), "TornadoMaterial").GetValue(null);
        private static readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
        private static readonly FloatRange PartsDistance = new FloatRange(1f, 10f);
        private const float ZOffsetBias = -4f;

        public static float Scale(Tornado t)
        {
            CompAtmosphereTornado comp = t.GetComp<CompAtmosphereTornado>();
            return comp != null ? comp.Props.renderScale : 1f;
        }

        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Tornado __instance)
        {
            float scale = Scale(__instance);
            if (scale == 1f || TornadoMaterial == null) return true;
            Vector2 center = RealPosition(__instance);
            float fade = FadeInOut(__instance);
            int ticks = Find.TickManager.TicksGame;
            int id = __instance.thingIDNumber;
            Rand.PushState();
            Rand.Seed = id;
            for (int i = 0; i < 180; i++)
                DrawPart(center, scale, fade, ticks, id, PartsDistance.RandomInRange, Rand.Range(0f, 360f), Rand.Range(0.9f, 1.1f), Rand.Range(0.52f, 0.88f));
            Rand.PopState();
            return false;
        }

        private static void DrawPart(Vector2 center, float scale, float fade, int ticks, int id, float d, float initialAngle, float speed, float colorMultiplier)
        {
            float angle = (initialAngle + ticks * (25f * speed / d)) % 360f;
            float adjusted = d * Mathf.Min(d / 8f, 1f) * Mathf.Min(d / 8f, 1f);
            Vector2 offset = center.Moved(angle, adjusted) - center;
            offset.y += d * 4f + ZOffsetBias;
            Vector2 v = center + offset * scale;
            Vector3 pos = new Vector3(v.x, AltitudeLayer.Weather.AltitudeFor() + 0.03658537f * Rand.Range(0f, 1f), v.y);
            float size = d * 3f * scale;
            float alpha = 1f;
            if (angle > 270f) alpha = GenMath.LerpDouble(270f, 360f, 0f, 1f, angle);
            else if (angle > 180f) alpha = GenMath.LerpDouble(180f, 270f, 1f, 0f, angle);
            float rel = Mathf.Min(d / (PartsDistance.max + 2f), 1f);
            float swayShare = Mathf.InverseLerp(0.18f, 0.4f, rel);
            pos += new Vector3(Mathf.Sin(ticks / 1000f + id * 10) * 2f * scale, 0f, 0f) * swayShare;
            float a = Mathf.Max(1f - rel, 0f) * alpha * fade;
            Block.SetColor(ShaderPropertyIDs.Color, new Color(colorMultiplier, colorMultiplier, colorMultiplier, a));
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.Euler(0f, angle, 0f), new Vector3(size, 1f, size)), TornadoMaterial, 0, null, 0, Block);
        }
    }

    [HarmonyPatch(typeof(Tornado), nameof(Tornado.DrawSize), MethodType.Getter)]
    internal static class Tornado_DrawSize_ScalePatch
    {
        public static void Postfix(Tornado __instance, ref Vector2 __result) { __result *= Tornado_DrawAt_ScalePatch.Scale(__instance); }
    }

    [HarmonyPatch(typeof(Tornado), "Tick")]
    internal static class Tornado_Tick_AtmospherePatch
    {
        [HarmonyPriority(Priority.Last)]
        public static bool Prefix(Tornado __instance)
        {
            if (!__instance.Spawned) return true;
            AtmosphereMapComponent atmosphere = __instance.Map.GetComponent<AtmosphereMapComponent>();
            CompAtmosphereTornado comp = __instance.GetComp<CompAtmosphereTornado>();
            if (atmosphere == null || comp == null || !atmosphere.HasEngine) return true;
            comp.TickTornado(__instance, atmosphere);
            return false;
        }
    }

        public static class TornadoGenesis
    {
                public static float P0 = 0.06f;
        public const int AfternoonStartHour = 12, AfternoonEndHour = 21;
                public const int WarningHours = 3;

        private static ThingDef TornadoDef => DefDatabase<ThingDef>.GetNamedSilentFail("Tornado");

        public static void HourlyCheck(Map map, AtmosphereMapComponent atmosphere)
        {
            if (!AtmosphereOverhaulSettings.NaturalTornadoes || map == null || map.IsPocketMap || map.Biome == null || map.Biome.inVacuum) return;
            ThingDef def = TornadoDef;
            if (def == null) return;
            if (atmosphere.tornadoDueTick >= 0)
            {

                if (Find.TickManager.TicksGame < atmosphere.tornadoDueTick) return;
                atmosphere.tornadoDueTick = -1;
                if (map.listerThings.ThingsOfDef(def).Count == 0) Spawn(map, IntVec3.Invalid, true);
                return;
            }
            if (map.listerThings.ThingsOfDef(def).Count > 0) return;
            int hour = GenLocalDate.HourOfDay(map) + WarningHours;
            if (hour < AfternoonStartHour || hour >= AfternoonEndHour) return;
            if (!TryIndex(map, out float index, out _)) return;
            if (index < 1f) return;
            if (!Rand.Chance(P0 * (Mathf.Min(3f, index) - 1f))) return;
            atmosphere.tornadoDueTick = Find.TickManager.TicksGame + WarningHours * GenDate.TicksPerHour;
            string name = map.Parent != null ? map.Parent.LabelCap : map.Tile.ToString();
            Find.LetterStack.ReceiveLetter("AO_TornadoWarningLabel".Translate(), "AO_TornadoWarningText".Translate(name, WarningHours),
                LetterDefOf.NegativeEvent, new TargetInfo(map.Center, map));
        }

                public static bool TryIndex(Map map, out float index, out string detail)
        {
            index = 0f; detail = null;
            GlobalAtmosphereFrame frame = Frame(map, out int tile, out int n);
            if (frame == null || frame.LayerTemperature == null || frame.LayerPressure == null) return false;
            float T(int l) => GlobalQuantization.DecodeLayerTemperature(frame.LayerTemperature[l * n + tile]) + 273.15f;
            float P(int l) => GlobalQuantization.DecodeLayerPressure(frame.LayerPressure[l * n + tile]);
            float U(int l) => GlobalQuantization.DecodeWind(frame.LayerWindEast[l * n + tile]);
            float V(int l) => GlobalQuantization.DecodeWind(frame.LayerWindNorth[l * n + tile]);
            float rh = GlobalQuantization.DecodeHumidity01(frame.LayerHumidity[7 * n + tile]);
            GlobalMapWeather.TryGetPrecipitation(map, out float rain, out _, out _);
            index = TornadoEnvironment.Index(T(7), rh, P(7), U(7), V(7), U(6), V(6), T(5), P(5), T(4), P(4), T(3), P(3), U(3), V(3), rain);
            float pe = TornadoEnvironment.ThetaE(T(7), P(7), TornadoEnvironment.Saturation(T(7)) * rh);
            float env = Mathf.Min(TornadoEnvironment.ThetaE(T(5), P(5), TornadoEnvironment.Saturation(T(5))),
                Mathf.Min(TornadoEnvironment.ThetaE(T(4), P(4), TornadoEnvironment.Saturation(T(4))), TornadoEnvironment.ThetaE(T(3), P(3), TornadoEnvironment.Saturation(T(3)))));
            float deep = new Vector2(U(3) - U(7), V(3) - V(7)).magnitude, low = new Vector2(U(6) - U(7), V(6) - V(7)).magnitude;
            detail = $"index {index:0.00}: instability {pe - env:0.0} K, deep shear {deep:0.0} m/s, low shear {low:0.0} m/s, RH {rh * 100f:0}%, rain {rain:0.0} mm/h";
            return true;
        }

                public static bool TrySteering(Map map, out Vector2 steer)
        {
            steer = Vector2.zero;
            GlobalAtmosphereFrame frame = Frame(map, out int tile, out int n);
            if (frame == null || frame.LayerWindEast == null) return false;
            float e = 0.5f * (GlobalQuantization.DecodeWind(frame.LayerWindEast[6 * n + tile]) + GlobalQuantization.DecodeWind(frame.LayerWindEast[5 * n + tile]));
            float no = 0.5f * (GlobalQuantization.DecodeWind(frame.LayerWindNorth[6 * n + tile]) + GlobalQuantization.DecodeWind(frame.LayerWindNorth[5 * n + tile]));
            steer = new Vector2(e, no);
            return true;
        }

        private static GlobalAtmosphereFrame Frame(Map map, out int tile, out int n)
        {
            tile = -1; n = 0;
            if (map == null || !map.Tile.Valid) return null;
            GlobalAtmosphereWorldComponent world = GlobalAtmosphereWorldComponent.Current;
            GlobalAtmosphereFrame frame = world != null && world.Reader != null ? world.Reader.PublishedFrame : null;
            if (frame == null) return null;
            tile = map.Tile.tileId; n = frame.TileCount;
            return tile >= 0 && tile < n ? frame : null;
        }

                public static Thing Spawn(Map map, IntVec3 at, bool natural)
        {
            ThingDef def = TornadoDef;
            if (def == null) return null;
            if (!at.IsValid)
            {
                Vector2 dir = TrySteering(map, out Vector2 s) && s.sqrMagnitude > 0.01f ? s.normalized : Rand.UnitVector2;
                float size = Mathf.Min(map.Size.x, map.Size.z);
                Vector2 c = new Vector2(map.Size.x * 0.5f, map.Size.z * 0.5f) - dir * size * 0.33f + new Vector2(-dir.y, dir.x) * Rand.Range(-0.25f, 0.25f) * size;
                at = new IntVec3(Mathf.Clamp((int)c.x, 6, map.Size.x - 7), 0, Mathf.Clamp((int)c.y, 6, map.Size.z - 7));
            }
            Thing tornado = GenSpawn.Spawn(def, at, map);
            CompAtmosphereTornado comp = tornado.TryGetComp<CompAtmosphereTornado>();
            if (comp != null) comp.natural = natural;
            if (natural)
                Find.LetterStack.ReceiveLetter("AO_TornadoLetterLabel".Translate(), "AO_TornadoLetterText".Translate(),
                    LetterDefOf.ThreatBig, new TargetInfo(at, map));
            return tornado;
        }
    }

    [HarmonyPatch(typeof(OrbitalStrike), nameof(OrbitalStrike.StartStrike))]
    internal static class OrbitalStrike_StartStrike_BeamPatch
    {
        public static void Postfix(OrbitalStrike __instance)
        {
            if (!(__instance is PowerBeam) || !__instance.Spawned) return;
            __instance.Map.GetComponent<AtmosphereMapComponent>()?.StartBeam(__instance, __instance.duration);
        }
    }
}
