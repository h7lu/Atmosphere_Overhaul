using System;
using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public class CompSingleFieldFan : ThingComp, IThingGlower
    {
        private float outputPowerWatts = -1f;
        private float storedEnergyJoules = -1f;
        private int lastEnergyTick = -1;
        private int registeredSlotCount;
        private static Texture2D reverseIcon;
        private bool running;
        private int nextSourceCheckTick;
        private Rot4 lastRotation = Rot4.Invalid;
        private IntVec3 lastPosition = IntVec3.Invalid;
        private readonly List<AtmosphereSourceHandle> handles = new List<AtmosphereSourceHandle>();
        private CompPowerTrader power;
        private CompFlickable flick;
        private CompBreakdownable breakdown;
        private CompGlower indicator;
        private Gizmo outputGizmo, rotationGizmo, energyGizmo;

        public CompProperties_SingleFieldFan Props { get { return (CompProperties_SingleFieldFan)props; } }
        public float OutputPowerWatts { get { return !Props.allowOutputAdjustment || outputPowerWatts < 0f ? Props.defaultPowerWatts : outputPowerWatts; } }
        public float StoredEnergyJoules { get { return Math.Max(0f, storedEnergyJoules); } }
        public bool IsRunning { get { return running && parent.Spawned; } }
        public float TargetWindSpeed { get { return SingleFieldFanMath.WindSpeed(OutputPowerWatts, Props.maxPowerWatts, Props.ratedFreeAirFlowM3PerSecond, Props.outletAreaM2); } }

        public override void Initialize(CompProperties properties)
        {
            base.Initialize(properties);
            outputPowerWatts = Props.defaultPowerWatts;
            storedEnergyJoules = Props.initialStoredEnergyJoules;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref outputPowerWatts, "fanOutputPowerWatts", Props.defaultPowerWatts);
            Scribe_Values.Look(ref storedEnergyJoules, "fanStoredEnergyJoules", Props.initialStoredEnergyJoules);
            Scribe_Values.Look(ref registeredSlotCount, "fanRegisteredSlots", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (!Finite(outputPowerWatts)) outputPowerWatts = Props.defaultPowerWatts;
                if (!Finite(storedEnergyJoules)) storedEnergyJoules = 0f;
                outputPowerWatts = Mathf.Clamp(outputPowerWatts, 0f, Props.maxPowerWatts);
                storedEnergyJoules = Mathf.Clamp(storedEnergyJoules, 0f, Props.storedEnergyCapacityJoules);
                registeredSlotCount = Math.Max(0, Math.Min(4096, registeredSlotCount));
                lastEnergyTick = -1;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            CacheComps();
            lastEnergyTick = CurrentTick;
            RecoverHandles();
            Refresh(true);
        }

        public override void PostMapInit()
        {
            base.PostMapInit();
            RecoverHandles();
            Refresh(true);
        }

        private void CacheComps()
        {
            power = parent.GetComp<CompPowerTrader>();
            flick = parent.GetComp<CompFlickable>();
            breakdown = parent.GetComp<CompBreakdownable>();
            indicator = parent.GetComp<CompGlower>();
        }

        public override void CompTick() { Refresh(false); }
        public override void CompTickInterval(int delta) { Refresh(false); }

        public override void ReceiveCompSignal(string signal)
        {
            base.ReceiveCompSignal(signal);
            if (parent.Spawned && (signal == "PowerTurnedOn" || signal == "PowerTurnedOff"
                || signal == "FlickedOn" || signal == "FlickedOff" || signal == "Breakdown" || signal == "Repaired")) Refresh(true);
        }

        public void SetOutputPower(float watts)
        {
            if (!Props.allowOutputAdjustment || !Finite(watts)) return;
            SettleStoredEnergy();
            outputPowerWatts = Mathf.Clamp(watts, 0f, Props.maxPowerWatts);
            Refresh(true);
        }

                public float AddStoredEnergy(float joules)
        {
            if (Props.powerSource != FanPowerSource.StoredEnergy || !Finite(joules) || joules <= 0f) return 0f;
            SettleStoredEnergy();
            float accepted = Mathf.Min(joules, Props.storedEnergyCapacityJoules - StoredEnergyJoules);
            storedEnergyJoules = StoredEnergyJoules + accepted;
            Refresh(true);
            return accepted;
        }

        private void SettleStoredEnergy()
        {
            int tick = CurrentTick;
            int elapsed = lastEnergyTick < 0 ? 0 : Math.Max(0, tick - lastEnergyTick);
            if (running && Props.powerSource == FanPowerSource.StoredEnergy)
                storedEnergyJoules = SingleFieldFanMath.ConsumeEnergy(StoredEnergyJoules, OutputPowerWatts, elapsed);
            lastEnergyTick = tick;
        }

        private void Refresh(bool force)
        {
            SettleStoredEnergy();
            if (!parent.Spawned) { running = false; return; }
            if (Props.powerSource == FanPowerSource.Electricity && power != null && power.PowerOutput != -OutputPowerWatts)
                power.PowerOutput = -OutputPowerWatts;
            bool next = OutputPowerWatts > 0f && (flick == null || flick.SwitchIsOn)
                && (breakdown == null || !breakdown.BrokenDown)
                && (Props.powerSource == FanPowerSource.Unlimited
                    || (Props.powerSource == FanPowerSource.Electricity ? power != null && power.PowerOn
                    : Props.powerSource == FanPowerSource.StoredEnergy && StoredEnergyJoules >= OutputPowerWatts / 60f));
            bool changed = next != running;
            running = next;

            if (changed) parent.GetComp<CompAirVent>()?.NotifyOpenChanged();

            if (running && CurrentTick >= nextSourceCheckTick)
            {
                nextSourceCheckTick = CurrentTick + 30;
                force |= !WindRegistrationIsCurrent();
            }
            if (force || changed || parent.Rotation != lastRotation || parent.Position != lastPosition)
            {
                if (running) ReconcileWind(); else RemoveWind(parent.Map);
                lastRotation = parent.Rotation; lastPosition = parent.Position;
                if (indicator != null) indicator.UpdateLit(parent.Map);
            }
        }

        private static string SourceKey(int slot) { return "singleFieldFan:" + slot; }

        private bool WindRegistrationIsCurrent()
        {
            if (handles.Count == 0) return false;
            for (int i = 0; i < handles.Count; i++)
            {
                AtmosphereSourceHandle actual;
                if (!handles[i].IsValid || !AtmosphereInterface.TryGetContinuousSourceHandle(
                    parent.Map, parent, SourceKey(i), out actual)
                    || actual.MapId != handles[i].MapId || actual.SourceId != handles[i].SourceId)
                    return false;
            }
            return true;
        }

        private void RecoverHandles()
        {
            if (!parent.Spawned) return;
            for (int i = 0; i < registeredSlotCount; i++)
            {
                AtmosphereSourceHandle handle;
                AtmosphereInterface.TryGetContinuousSourceHandle(parent.Map, parent, SourceKey(i), out handle);
                if (i < handles.Count) handles[i] = handle; else handles.Add(handle);
            }
        }

        private void ReconcileWind()
        {
            CellRect rect = SingleFieldFanMath.FieldRect(parent.Position, parent.Rotation, Props.windFieldSize, Props.windFieldOffset);
            Vector2 direction = parent.Rotation.AsVector2;
            AtmosphereSourceRates rates = new AtmosphereSourceRates { MaintainTargetWind = true,
                TargetWind = direction * TargetWindSpeed, TargetWindBlendPerTick = Props.windResponsePerTick };
            int slot = 0;
            foreach (IntVec3 cell in rect)
            {
                if (slot >= handles.Count) handles.Add(AtmosphereSourceHandle.Invalid);
                if (!cell.InBounds(parent.Map))
                {
                    AtmosphereInterface.UnregisterContinuousSource(parent.Map, parent, handles[slot]);
                    handles[slot++] = AtmosphereSourceHandle.Invalid;
                    continue;
                }
                if (!AtmosphereInterface.UpdateContinuousSource(parent.Map, parent, handles[slot], cell, rates))
                    handles[slot] = AtmosphereInterface.RegisterContinuousSource(parent.Map, parent, SourceKey(slot), cell, rates);
                slot++;
            }
            for (int i = slot; i < handles.Count; i++) AtmosphereInterface.UnregisterContinuousSource(parent.Map, parent, handles[i]);
            if (handles.Count > slot) handles.RemoveRange(slot, handles.Count - slot);
            registeredSlotCount = slot;
        }

        private void RemoveWind(Map map)
        {
            if (map != null)
                for (int i = 0; i < handles.Count; i++) AtmosphereInterface.UnregisterContinuousSource(map, parent, handles[i]);
            handles.Clear(); registeredSlotCount = 0;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            SettleStoredEnergy(); RemoveWind(map); running = false;
            base.PostDeSpawn(map, mode);
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            RemoveWind(previousMap); running = false;
            base.PostDestroy(mode, previousMap);
        }

        public bool ShouldBeLitNow() { return IsRunning && Props.lightRadius > 0f && Props.lightIntensity > 0f; }

        public bool TryRotate(bool clockwise)
        {
            if (!parent.Spawned) return false;
            return TryRotateTo(parent.Rotation.Rotated(clockwise ? RotationDirection.Clockwise : RotationDirection.Counterclockwise));
        }

                public bool TryReverse()
        {
            if (!parent.Spawned) return false;
            return TryRotateTo(parent.Rotation.Opposite);
        }

        private bool TryRotateTo(Rot4 next)
        {
            if (!Props.allowEasyRotation || !parent.Spawned || !parent.def.rotatable) return false;
            Map map = parent.Map;
            IntVec3 position = parent.Position;
            CellRect oldFootprint = parent.OccupiedRect();
            CellRect target = GenAdj.OccupiedRect(position, next, parent.def.size);
            foreach (IntVec3 cell in target)
            {
                if (!cell.InBounds(map)) return RejectRotation();
                foreach (Thing thing in cell.GetThingList(map))
                    if (thing != parent && ((thing is Pawn && !oldFootprint.Contains(cell))
                        || GenSpawn.SpawningWipes(parent.def, thing.def))) return RejectRotation();
            }
            AcceptanceReport allowed = GenConstruct.CanPlaceBlueprintAt(parent.def, position, next, map,
                thingToIgnore: parent, thing: parent, stuffDef: parent.Stuff);
            if (!allowed.Accepted) return RejectRotation();
            if (parent.def.size.x == 1 && parent.def.size.z == 1)
            {
                parent.Rotation = next;
                map.mapDrawer.MapMeshDirty(position, MapMeshFlagDefOf.Things);
                map.mapDrawer.MapMeshDirty(position, MapMeshFlagDefOf.Buildings);
                Refresh(true);
            }
            else
            {

                parent.DeSpawn(DestroyMode.Vanish);
                GenSpawn.Spawn(parent, position, map, next, WipeMode.Vanish);
            }
            return true;
        }

        private bool RejectRotation()
        {
            Messages.Message("AO_FanRotationBlocked".Translate(), parent, MessageTypeDefOf.RejectInput, false);
            return false;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo gizmo in base.CompGetGizmosExtra()) yield return gizmo;
            if (!parent.Spawned || parent.Faction != Faction.OfPlayer) yield break;
            if (Props.powerSource == FanPowerSource.StoredEnergy)
            {
                if (energyGizmo == null) energyGizmo = new GizmoFanStoredEnergy(this);
                yield return energyGizmo;
                if (Prefs.DevMode || DebugSettings.godMode)
                    yield return new Command_Action
                    {
                        defaultLabel = "AO_FanDevRefill".Translate(),
                        defaultDesc = "AO_FanDevRefillTip".Translate(),
                        action = () => AddStoredEnergy(Props.storedEnergyCapacityJoules)
                    };
            }
            if (Props.allowOutputAdjustment)
            {
                if (outputGizmo == null) outputGizmo = new GizmoFanOutput(this);
                yield return outputGizmo;
            }
            if (Props.allowEasyRotation && parent.def.rotatable && Props.reverseOnly)
            {
                if (reverseIcon == null) reverseIcon = ContentFinder<Texture2D>.Get("UI/Gizmos/Fan/rotateClockwise");
                yield return new Command_Action
                {
                    defaultLabel = "AO_DuctFanReverse".Translate(),
                    defaultDesc = "AO_DuctFanReverseDesc".Translate(),
                    icon = reverseIcon,
                    action = () => TryReverse()
                };
            }
            else if (Props.allowEasyRotation && parent.def.rotatable)
            {
                if (rotationGizmo == null) rotationGizmo = new GizmoFanRotation(this);
                yield return rotationGizmo;
            }
        }

        public override string CompInspectStringExtra()
        {
            string text = "AO_FanOutputReadout".Translate(OutputPowerWatts.ToString("0"), Props.maxPowerWatts.ToString("0"))
                + "\n" + (IsRunning ? "AO_FanWindReadout".Translate(TargetWindSpeed.ToString("0.0")) : "AO_FanStopped".Translate());
            if (Props.powerSource == FanPowerSource.StoredEnergy)
                text += "\n" + "AO_FanEnergyReadout".Translate(StoredEnergyJoules.ToString("0"), Props.storedEnergyCapacityJoules.ToString("0"));
            return text;
        }

        private static int CurrentTick { get { return Find.TickManager != null ? Find.TickManager.TicksGame : 0; } }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
