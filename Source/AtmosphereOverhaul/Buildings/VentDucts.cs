using System.Collections.Generic;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.Simulation;
using AtmosphereOverhaul.RimWorld;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public class CompProperties_DuctNode : CompProperties
    {
        public CompProperties_DuctNode() { compClass = typeof(CompDuctNode); }
    }

    public class CompDuctNode : ThingComp
    {
        internal const string HiddenDefName = "AO_HiddenVentDuct";

                internal byte Layer
        {
            get
            {
                if (parent.def.defName == HiddenDefName) return DuctNetwork.LayerHidden;
                CompVentGrille grille = parent.GetComp<CompVentGrille>();
                if (grille != null) return grille.UsesHiddenGrid ? DuctNetwork.LayerDeviceHidden : DuctNetwork.LayerDevice;
                CompDuctFan fan = parent.GetComp<CompDuctFan>();
                if (fan != null) return fan.UsesHiddenGrid ? DuctNetwork.LayerDeviceHidden : DuctNetwork.LayerDevice;
                return DuctNetwork.LayerCommon;
            }
        }

                internal bool IsDuct { get { return parent.GetComp<CompVentGrille>() == null && parent.GetComp<CompDuctFan>() == null; } }
        internal bool IsHiddenDuct { get { return parent.def.defName == HiddenDefName; } }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            AtmosphereComponentCache.Get(parent.Map)?.RegisterDuctNode(this);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            AtmosphereComponentCache.Get(map)?.DeregisterDuctNode(this);
        }

        public override string CompInspectStringExtra()
        {
            if (!parent.Spawned || parent.GetComp<CompVentGrille>() != null || parent.GetComp<CompDuctFan>() != null) return null;
            return DuctReadouts.CellLine(parent);
        }
    }

    public class CompProperties_VentGrille : CompProperties
    {
                public bool floor;
        public CompProperties_VentGrille() { compClass = typeof(CompVentGrille); }
    }

        public class CompVentGrille : ThingComp
    {
        private bool open = true;
        private byte grid;
        private static Texture2D openIcon;

        public CompProperties_VentGrille Props { get { return (CompProperties_VentGrille)props; } }

                public IntVec3 DuctCell { get { return Props.floor ? parent.Position : parent.Position + parent.Rotation.FacingCell; } }

        public float EffectiveOpening { get { return open ? 1f : 0f; } }

                internal bool UsesHiddenGrid { get { return DuctGridChoice.UsesHidden(parent, grid, DuctCell, Props.floor); } }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);

            parent.Map.designationManager.DesignationOn(parent, DesignationDefOf.Flick)?.Delete();
            AtmosphereComponentCache.Get(parent.Map)?.RegisterDuctGrille(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref open, "switchOn", true);
            Scribe_Values.Look(ref grid, "ductGrid", (byte)0);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            if (openIcon == null) openIcon = ContentFinder<Texture2D>.Get("UI/Commands/Vent");
            yield return new Command_Toggle
            {
                defaultLabel = "AO_DuctGrilleToggle".Translate(),
                defaultDesc = "AO_DuctGrilleToggleDesc".Translate(),
                icon = openIcon,
                isActive = () => open,
                toggleAction = () => { open = !open; }
            };
            Gizmo choice = DuctGridChoice.MakeGizmo(parent, () => grid, v => grid = v, DuctCell, Props.floor);
            if (choice != null) yield return choice;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            AtmosphereComponentCache.Get(map)?.DeregisterDuctGrille(this);
        }

        public override string CompInspectStringExtra()
        {
            if (!parent.Spawned) return null;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(parent.Map);
            if (component == null) return null;
            bool connected; float flow;
            if (!component.TryGetDuctGrilleReadout(parent, out connected, out flow) || !connected)
                return parent.GetComp<CompRoofCowl>() != null ? null : (string)"AO_DuctNotConnected".Translate();
            string line = EffectiveOpening > 0f ? DuctReadouts.FlowLine(flow) : (string)"AO_DuctGrilleClosed".Translate();
            string air = Props.floor ? DuctReadouts.CellLine(parent) : null;
            return air != null ? line + "\n" + air : line;
        }
    }

    public class CompProperties_RoofCowl : CompProperties
    {
                public Vector2 capDrawSize = Vector2.zero;
                public float capYOffset = 0.25f;
        public CompProperties_RoofCowl() { compClass = typeof(CompRoofCowl); }
    }

        public class CompRoofCowl : ThingComp
    {
        public bool UnderConstructedRoof
        {
            get
            {
                if (!parent.Spawned) return false;
                RoofDef roof = parent.Map.roofGrid.RoofAt(parent.Position);
                return roof != null && !roof.isNatural;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            AtmosphereComponentCache.Get(parent.Map)?.RegisterDuctCowl(this);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            AtmosphereComponentCache.Get(map)?.DeregisterDuctCowl(this);
        }

        public override string CompInspectStringExtra()
        {
            if (!parent.Spawned) return null;
            if (!UnderConstructedRoof) return "AO_CowlNoRoof".Translate();
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(parent.Map);
            bool connected; float flow;
            if (component == null || !component.TryGetDuctSkyReadout(parent, out connected, out flow) || !connected) return null;
            float perSecond = Mathf.Abs(flow);
            if (perSecond < 0.005f) return "AO_CowlIdle".Translate();
            return (flow > 0f ? "AO_CowlIn" : "AO_CowlOut").Translate(perSecond.ToString("0.00"));
        }
    }

        public class PlaceWorker_RoofCowl : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            if (VacuumEnvironment.IsVacuumMap(map)) return "AO_CowlNoVacuum".Translate();
            RoofDef roof = map.roofGrid.RoofAt(loc);
            if (roof == null || roof.isNatural) return "AO_CowlNeedsRoof".Translate();
            return true;
        }
    }

    public class CompProperties_DuctFan : CompProperties
    {
        public CompProperties_DuctFan() { compClass = typeof(CompDuctFan); }
    }

    public class CompDuctFan : ThingComp
    {
        private float speed = 1f;
        private CompPowerTrader power;
        private CompFlickable flick;
        private byte grid;
        private GizmoFanRotation rotationGizmo;

        internal bool UsesHiddenGrid { get { return DuctGridChoice.UsesHidden(parent, grid, parent.Position, true); } }

        public float EffectiveSpeed
        {
            get
            {
                if (power != null && !power.PowerOn) return 0f;
                if (flick != null && !flick.SwitchIsOn) return 0f;
                return Mathf.Clamp01(speed);
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            power = parent.GetComp<CompPowerTrader>();
            flick = parent.GetComp<CompFlickable>();
            AtmosphereComponentCache.Get(parent.Map)?.RegisterDuctFan(this);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            AtmosphereComponentCache.Get(map)?.DeregisterDuctFan(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref speed, "ductFanSpeed", 1f);
            Scribe_Values.Look(ref grid, "ductGrid", (byte)0);
        }

                internal void SetDrawWatts(float watts)
        {
            if (power == null || (flick != null && !flick.SwitchIsOn)) return;
            float draw = speed > 0f ? Mathf.Max((float)Simulation.DuctNetwork.FanIdleWatts, watts) : 0f;
            if (power.PowerOutput != -draw) power.PowerOutput = -draw;
        }

                private void Rotate(bool clockwise)
        {
            if (!parent.Spawned) return;
            parent.Rotation = parent.Rotation.Rotated(clockwise ? RotationDirection.Clockwise : RotationDirection.Counterclockwise);
            parent.Map.mapDrawer.MapMeshDirty(parent.Position, MapMeshFlagDefOf.Things);
            parent.Map.mapDrawer.MapMeshDirty(parent.Position, MapMeshFlagDefOf.Buildings);
            AtmosphereComponentCache.Get(parent.Map)?.NotifyDuctLayoutChanged();
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            yield return new GasSliderGizmo("AO_DuctFanSpeed".Translate(), "AO_DuctFanSpeedTip".Translate(),
                () => speed, v => speed = Mathf.Round(v * 100f) / 100f,
                () => "AO_DuctFanSpeedBar".Translate((speed * 100f).ToString("0")));
            if (rotationGizmo == null) rotationGizmo = new GizmoFanRotation(Rotate);
            yield return rotationGizmo;
            Gizmo choice = DuctGridChoice.MakeGizmo(parent, () => grid, v => grid = v, parent.Position, true);
            if (choice != null) yield return choice;
        }

        public override string CompInspectStringExtra()
        {
            if (!parent.Spawned) return null;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(parent.Map);
            if (component == null) return null;
            bool connected; float pressure, flow, watts;
            if (!component.TryGetDuctFanReadout(parent, out connected, out pressure, out flow, out watts) || !connected)
                return "AO_DuctFanNoDuct".Translate();
            return "AO_DuctFanReadout".Translate(pressure.ToString("0"), Mathf.Abs(flow).ToString("0.00"));
        }
    }

        internal static class DuctGridChoice
    {
        internal const byte Auto = 0, Plain = 1, Hidden = 2;
        private static Texture2D plainIcon, hiddenIcon;

        internal static bool UsesHidden(Thing device, byte choice, IntVec3 ductCell, bool floor)
        {
            if (choice == Plain) return false;
            if (choice == Hidden) return true;
            if (!device.Spawned) return false;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(device.Map);
            int plainCells, hiddenCells;
            if (component == null) return false;
            component.DuctGridsTouching(ductCell, floor, out plainCells, out hiddenCells);
            return plainCells == 0 && hiddenCells > 0;
        }

        internal static Gizmo MakeGizmo(Thing device, System.Func<byte> get, System.Action<byte> set, IntVec3 ductCell, bool floor)
        {
            if (!device.Spawned) return null;
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(device.Map);
            int plainCells, hiddenCells;
            if (component == null) return null;
            component.DuctGridsTouching(ductCell, floor, out plainCells, out hiddenCells);
            if (plainCells <= 1 || hiddenCells <= 1) return null;
            bool hidden = UsesHidden(device, get(), ductCell, floor);
            if (plainIcon == null)
            {
                plainIcon = ContentFinder<Texture2D>.Get("Things/Buildings/VentDuct_MenuIcon");
                hiddenIcon = ContentFinder<Texture2D>.Get("Things/Buildings/HiddenVentDuct_MenuIcon");
            }
            return new Command_Action
            {
                defaultLabel = (hidden ? "AO_DuctGridHidden" : "AO_DuctGridPlain").Translate(),
                defaultDesc = "AO_DuctGridDesc".Translate(),
                icon = hidden ? hiddenIcon : plainIcon,
                action = () =>
                {
                    set(hidden ? Plain : Hidden);
                    if (device.Spawned) AtmosphereComponentCache.Get(device.Map)?.NotifyDuctLayoutChanged();
                }
            };
        }
    }

    internal static class DuctReadouts
    {
        internal static string CellLine(Thing thing)
        {
            AtmosphereMapComponent component = AtmosphereComponentCache.Get(thing.Map);
            float celsius, pressure, speed, oxygen;
            CompDuctNode node = (thing as ThingWithComps)?.GetComp<CompDuctNode>();
            bool hidden = node != null && DuctNetwork.IsHiddenLayer(node.Layer);
            if (component == null || !component.TryGetDuctCellReadout(thing.Position, hidden, out celsius, out pressure, out speed, out oxygen)) return null;
            return "AO_DuctAir".Translate(celsius.ToStringTemperature("F1"), (pressure / 100f).ToString("0"),
                speed.ToString("0.00"), (oxygen / 100f).ToStringPercent("F0"));
        }

        internal static string FlowLine(float flow)
        {
            float perSecond = Mathf.Abs(flow);
            if (perSecond < 0.005f) return "AO_DuctGrilleIdle".Translate();
            return (flow > 0f ? "AO_DuctGrilleIn" : "AO_DuctGrilleOut").Translate(perSecond.ToString("0.00"));
        }
    }
}
