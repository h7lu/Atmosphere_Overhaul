using System;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public sealed class CompProperties_PairedJet : CompProperties
    {
        public IntVec2 inletSize = new IntVec2(1, 1), inletOffset = new IntVec2(0, -2);
        public IntVec2 outletSize = new IntVec2(1, 3), outletOffset = new IntVec2(0, 3);
        public float fuelPerSecond = 10f, waterKgPerFuel = 1f;
        public float maxSpeed = 90f, halfSpeed = 30f, maxTemperature = 750f;
        public float maxPressureRatio = 2f, halfPressureRatio = 1.1f, inletPressureRatio = 0.5f;
        public float oxygenPercent = 13f, columnHeight = 5f;

        public float oxygenConsumptionPercent = 8f, flameoutOxygenKPa = 12f, relightOxygenKPa = 14f;
        public bool allowEasyRotation = true;
        public float lightRadius = 5f, lightIntensity = 0.2f;
        public float fullLightRadius = 15f, fullLightIntensity = 0.5f;
        public ColorInt lightColor = new ColorInt(255, 210, 170, 0);
        public CompProperties_PairedJet() { compClass = typeof(CompPairedJet); }
        public override IEnumerable<string> ConfigErrors(ThingDef def)
        {
            foreach (string e in base.ConfigErrors(def)) yield return e;
            if (inletSize.x <= 0 || inletSize.z <= 0 || outletSize.x <= 0 || outletSize.z <= 0
                || (long)inletSize.x * inletSize.z > 64 || (long)outletSize.x * outletSize.z > 64)
                yield return "Jet port sizes must each contain 1 to 64 cells.";
            if (fuelPerSecond <= 0f || columnHeight <= 0f || waterKgPerFuel < 0f)
                yield return "Jet fuel/column height must be positive; water yield nonnegative.";
            foreach (float value in new[] { fuelPerSecond, columnHeight, waterKgPerFuel, maxSpeed, halfSpeed,
                maxTemperature, maxPressureRatio, halfPressureRatio, inletPressureRatio, oxygenPercent })
                if (float.IsNaN(value) || float.IsInfinity(value)) yield return "Jet values must be finite.";
            if (maxSpeed < 0f || halfSpeed < 0f || halfSpeed > maxSpeed || maxPressureRatio < 1f
                || halfPressureRatio < 1f || halfPressureRatio > maxPressureRatio || inletPressureRatio < 0f
                || inletPressureRatio > 1f || oxygenPercent < 0f || oxygenPercent > 100f)
                yield return "Jet curve, pressure or oxygen settings are outside supported ranges.";
            bool hasFuel = false;
            foreach (var comp in def.comps) if (comp.compClass != null && typeof(CompRefuelable).IsAssignableFrom(comp.compClass)) hasFuel = true;
            if (!hasFuel) yield return "Paired jet requires CompRefuelable.";
            if (def.tickerType != TickerType.Normal) yield return "Jet requires Normal ticking.";
            foreach (float value in new[] { lightRadius, fullLightRadius, lightIntensity, fullLightIntensity })
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                    yield return "Jet light values must be finite and nonnegative.";
            if (lightIntensity > 1f || fullLightIntensity > 1f)
                yield return "Jet light intensity must be between zero and one.";
        }
    }

    public static class PairedJetMath
    {
        public static float LightCurve(float power, float low, float full)
        { return power <= 0.01f ? 0f : Mathf.Lerp(low, full, Mathf.Clamp01((power - 0.5f) * 2f)); }
        public static float Curve(float power, float half, float full)
        { power = Mathf.Clamp01(power); return power <= 0.5f ? Mathf.Lerp(0f, half, power * 2f) : Mathf.Lerp(half, full, power * 2f - 1f); }
    }

    public sealed class CompPairedJet : ThingComp
    {
        private float power;
        private int lastTick = -1;
        private int lastSubmittedTick = int.MinValue;
        private CompRefuelable fuel;
        private Gizmo gizmo;
        private readonly List<IntVec3> inlets = new List<IntVec3>();
        private readonly List<IntVec3> outlets = new List<IntVec3>();
        private AtmosphereMapComponent atmosphere;
        private bool flamedOut;
        private float intakeOxygenKPa = -1f;
                public bool FlamedOut { get { return flamedOut; } }

        public CompProperties_PairedJet Props { get { return (CompProperties_PairedJet)props; } }
        public float Power { get { return power; } }
                public bool IsRunning
        {
            get { return parent.Spawned && Find.TickManager.TicksGame - lastSubmittedTick <= RunningGraceTicks; }
        }
        private const int RunningGraceTicks = 150;
        public void SetPower(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            power = Mathf.Clamp01(value);
            if (parent != null && parent.Spawned) parent.GetComp<CompJetGlower>()?.RefreshLight();
        }
        public override void PostExposeData()
        {
            base.PostExposeData(); Scribe_Values.Look(ref power, "jetPowerFraction", 0f);
            Scribe_Values.Look(ref flamedOut, "jetFlamedOut", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { if (float.IsNaN(power) || float.IsInfinity(power)) power = 0f; SetPower(power); lastTick = -1; }
        }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            fuel = parent.GetComp<CompRefuelable>();
            lastTick = Find.TickManager.TicksGame;
#if RW17
            parent.Map.GetComponent<AtmosphereMapComponent>().SetPairedJetInstalled(this, true);
#endif
        }
        public override void CompTick() { Run(); }
        public override void CompTickInterval(int delta) { Run(); }
        private void Run()
        {
            int now = Find.TickManager.TicksGame;
            if (now == lastTick) return;
            lastTick = now;

            const int dt = 1;
            if (!parent.Spawned || power <= 0f || fuel == null || !fuel.HasFuel
                || parent.GetComp<CompFlickable>()?.SwitchIsOn == false
                || parent.GetComp<CompBreakdownable>()?.BrokenDown == true)
            { return; }
            float wanted = Props.fuelPerSecond * PairedJetMath.Curve(power, 0.2f, 1f) * dt / 60f;
            float paid = Mathf.Min(fuel.Fuel, wanted);
            if (paid <= 0f) return;
            float ticks = dt * paid / wanted;
            inlets.Clear(); outlets.Clear();
            foreach (var c in SingleFieldFanMath.FieldRect(parent.Position, parent.Rotation, Props.inletSize, Props.inletOffset))
                if (c.InBounds(parent.Map) && !c.Impassable(parent.Map)) inlets.Add(c);
            foreach (var c in SingleFieldFanMath.FieldRect(parent.Position, parent.Rotation, Props.outletSize, Props.outletOffset))
                if (c.InBounds(parent.Map) && !AirBlocked(c) && LaneOpenTo(c)) outlets.Add(c);
            if (inlets.Count == 0 || outlets.Count == 0)
            { return; }

            float intakeOxygenPercent = IntakeOxygen(out intakeOxygenKPa);
            if (intakeOxygenKPa >= 0f)
            {
                if (flamedOut && intakeOxygenKPa >= Props.relightOxygenKPa) SetFlamedOut(false);
                else if (!flamedOut && intakeOxygenKPa < Props.flameoutOxygenKPa) SetFlamedOut(true);
            }
            if (flamedOut) return;
            float fuelUse = PairedJetMath.Curve(power, 0.2f, 1f);

            float exhaustOxygen = Mathf.Max(0f, Mathf.Round(intakeOxygenPercent - Props.oxygenConsumptionPercent * fuelUse));
            Vector2 direction = parent.Rotation.AsVector2;
            float speed = PairedJetMath.Curve(power, Props.halfSpeed, Props.maxSpeed);
            float ambient = parent.Map.mapTemperature.OutdoorTemp;
            var config = new AtmosphereAirMoverSettings {
                CubicMetresPerTick = speed / (60f * inlets.Count), AirColumnHeightMetres = Props.columnHeight,
                InletDirection = Vector2.zero, OutletDirection = direction, MaxPressureRisePascals = 1000000f,
                ConditionExhaust = true, ExhaustSpeed = speed,
                ExhaustTemperatureFloor = Mathf.Lerp(ambient, Mathf.Max(ambient, Props.maxTemperature), Mathf.Clamp01(power * 2f - 1f)),
                ExhaustPressureRatio = 1f + PairedJetMath.Curve(power, Props.halfPressureRatio - 1f, Props.maxPressureRatio - 1f),
                InletPressureRatio = Mathf.Lerp(1f, Props.inletPressureRatio, power),
                ExhaustOxygenPercent = exhaustOxygen,
                WaterKgPerTick = paid * Props.waterKgPerFuel / (ticks * inlets.Count * outlets.Count)
            };
            bool submitted = false;
            foreach (var inlet in inlets) foreach (var outlet in outlets)
                submitted |= AtmosphereInterface.RegisterAirMover(parent.Map, parent,
                    "jet:" + inlet.x + ":" + inlet.z + ":" + outlet.x + ":" + outlet.z,
                    inlet, outlet, config, ticks).IsValid;
            if (submitted)
            {
                fuel.ConsumeFuel(paid); lastSubmittedTick = now;
                if (atmosphere == null || atmosphere.map != parent.Map) atmosphere = parent.Map.GetComponent<AtmosphereMapComponent>();
                if (atmosphere != null)
                    foreach (var inlet in inlets) atmosphere.NoteJetInlet(parent.Map.cellIndices.CellToIndex(inlet), this);
            }
        }
        private void SetFlamedOut(bool value)
        {
            if (flamedOut == value) return;
            flamedOut = value;
            if (value) AtmosphereInterface.UnregisterAirMovers(parent.Map, parent);
            parent.GetComp<CompJetGlower>()?.RefreshLight();
        }

                private bool AirBlocked(IntVec3 c)
        {
            Map map = parent.Map;
            if (parent.OccupiedRect().Contains(c)) return true;
            if (c.Impassable(map)) return true;
            Building_Door door = c.GetDoor(map);
            return door != null && !door.Open;
        }

                private bool LaneOpenTo(IntVec3 c)
        {
            IntVec3 step = parent.Rotation.FacingCell;
            CellRect body = parent.OccupiedRect();
            IntVec3 cell = c - step;
            for (int guard = 0; guard < 64 && !body.Contains(cell); guard++)
            {
                if (!cell.InBounds(parent.Map) || AirBlocked(cell)) return false;
                cell -= step;
            }
            return true;
        }

        private float IntakeOxygen(out float kPa)
        {
            kPa = -1f;
            Map map = parent.Map;
            if (atmosphere == null || atmosphere.map != map) atmosphere = map.GetComponent<AtmosphereMapComponent>();
            float percentSum = 0f, kPaSum = 0f;
            int samples = 0;
            bool vacuumMap = ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum;
            foreach (var inlet in inlets)
            {
                if (!AtmosphereInterface.TryGetOxygenPercent(map, inlet, out byte percent)) continue;

                if (atmosphere == null || !atmosphere.TryGetStaticPressurePascals(inlet, out float pascals)) continue;

                const float factor = 1f;
                percentSum += percent;
                kPaSum += percent * 0.01f * pascals * factor * 0.001f;
                samples++;
            }
            if (samples == 0) return 21f;
            kPa = kPaSum / samples;
            return percentSum / samples;
        }

        public override string CompInspectStringExtra()
        {
            if (!parent.Spawned || intakeOxygenKPa < 0f) return null;
            if (flamedOut)
                return "AO_JetFlamedOut".Translate(intakeOxygenKPa.ToString("0.0"), Props.relightOxygenKPa.ToString("0"));
            return power > 0.01f ? "AO_JetIntakeOxygen".Translate(intakeOxygenKPa.ToString("0.0")).ToString() : null;
        }

        public bool Rotate(bool clockwise)
        {
            if (!Props.allowEasyRotation || !parent.Spawned) return false;
            var map = parent.Map;
            var next = parent.Rotation.Rotated(clockwise ? RotationDirection.Clockwise : RotationDirection.Counterclockwise);
            var position = parent.Position;
            var old = parent.OccupiedRect();
            var target = GenAdj.OccupiedRect(position, next, parent.def.size);
            foreach (var cell in target)
            {
                if (!cell.InBounds(map)) return false;
                foreach (var thing in cell.GetThingList(map))
                    if (thing != parent && ((thing is Pawn && !old.Contains(cell)) || GenSpawn.SpawningWipes(parent.def, thing.def))) return false;
            }
            if (!GenConstruct.CanPlaceBlueprintAt(parent.def, position, next, map, thingToIgnore: parent, thing: parent, stuffDef: parent.Stuff).Accepted) return false;
            parent.DeSpawn(); GenSpawn.Spawn(parent, position, map, next, WipeMode.Vanish);
            return true;
        }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
#if RW17
            map?.GetComponent<AtmosphereMapComponent>()?.SetPairedJetInstalled(this, false);
#endif
            AtmosphereInterface.UnregisterAirMovers(map, parent);
            base.PostDeSpawn(map, mode);
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (var g in base.CompGetGizmosExtra()) yield return g;
            if (!parent.Spawned || parent.Faction != Faction.OfPlayer) yield break;
            if (gizmo == null) gizmo = new GizmoJetPower(this);
            yield return gizmo;
            if (Props.allowEasyRotation)
            {
                yield return new Command_Action { defaultLabel = "AO_FanRotateCW".Translate(),
                    icon = ContentFinder<Texture2D>.Get("UI/Gizmos/Fan/rotateClockwise"), action = () => Rotate(true) };
                yield return new Command_Action { defaultLabel = "AO_FanRotateCCW".Translate(),
                    icon = ContentFinder<Texture2D>.Get("UI/Gizmos/Fan/rotateCounterClockwise"), action = () => Rotate(false) };
            }
        }
    }

    public sealed class GizmoJetPower : Gizmo
    {
        private readonly CompPairedJet jet;
        public GizmoJetPower(CompPairedJet jet) { this.jet = jet; }
        public override float GetWidth(float maxWidth) { return 190f; }
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, 190f, Height);
            Widgets.DrawWindowBackground(rect);
            Widgets.Label(new Rect(rect.x + 8f, rect.y + 5f, 174f, 24f), "AO_JetPower".Translate());
            float next = Widgets.HorizontalSlider(new Rect(rect.x + 10f, rect.y + 34f, 170f, 24f),
                jet.Power * 100f, 0f, 100f, true, (jet.Power * 100f).ToString("0") + "%", "0", "100", 1f);
            if (Math.Abs(next - jet.Power * 100f) > 0.01f) jet.SetPower(next / 100f);
            return new GizmoResult(Mouse.IsOver(rect) ? GizmoState.Mouseover : GizmoState.Clear);
        }
    }
}
