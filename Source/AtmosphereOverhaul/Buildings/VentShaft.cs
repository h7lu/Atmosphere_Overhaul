using System.Collections.Generic;
using AtmosphereOverhaul.Patches;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
    public class CompProperties_VentShaft : CompProperties
    {
        public float fanWindSpeed = 5f;
        public float fanWatts = 200f;

        public float protectionBreakMtbDays = 30f;
        public FloatRange inspectionHours = new FloatRange(4f, 5f);
        public ThingSetMakerDef commonFinds, goodFinds, breachedFinds;
        public float daysPerFind = 4f;
        public int maxFinds = 8;
        public float daysForBestFinds = 40f;
        public float maxGoodShare = 0.6f;
        public float breachedFindChance = 0.4f;
        public float assaultPointsFactor = 0.1f;
        public int assaultSmokeBursts = 6;
        public int assaultEmergeDelayTicks = 600;
        public float assaultJamDamage = 0.4f;
                public GraphicData wellGraphic;
        public CompProperties_VentShaft() { compClass = typeof(CompVentShaft); }
    }

        public partial class CompVentShaft : ThingComp
    {
        internal const int ModeClosed = 0, ModeOpen = 1, ModeFan = 2;
        private int mode = ModeOpen;
        private CompPowerTrader power;
        private readonly List<int> fieldCells = new List<int>();
        private static Texture2D[] modeIcons;
        private static readonly string[] ModeIconPaths = { "UI/Gizmos/ShaftClosed", "UI/Gizmos/ShaftOpen", "UI/Gizmos/ShaftFan" };
        private static readonly string[] ModeLabels = { "AO_ShaftModeClosed", "AO_ShaftModeOpen", "AO_ShaftModeFan" };

        public CompProperties_VentShaft Props { get { return (CompProperties_VentShaft)props; } }

        public bool Closed { get { return mode == ModeClosed; } }

        public bool Running { get { return mode == ModeFan && (power == null || power.PowerOn); } }

        public float WindSpeed { get { return Running ? Props.fanWindSpeed : 0f; } }

        internal ShaftForcing Forcing
        {
            get
            {
                CellRect r = parent.OccupiedRect();
                return new ShaftForcing { X0 = r.minX, Z0 = r.minZ, Speed = WindSpeed };
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            power = parent.GetComp<CompPowerTrader>();
            fieldCells.Clear();
            foreach (IntVec3 c in FieldCells(parent.Position, parent.Map)) fieldCells.Add(parent.Map.cellIndices.CellToIndex(c));
            AtmosphereComponentCache.Get(parent.Map)?.RegisterShaft(this);
            SpawnOpening();
            UpdatePower();
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            DespawnOpening(map);
            AtmosphereComponentCache.Get(map)?.DeregisterShaft(this);
        }

        public override void PostPrintOnto(SectionLayer layer)
        {
            base.PostPrintOnto(layer);
            GraphicData g = Props.wellGraphic;
            if (g == null) return;
            Vector3 center = parent.TrueCenter();
            center.y = AltitudeLayer.PawnUnused.AltitudeFor();
            Printer_Plane.PrintPlane(layer, center + g.drawOffset, g.drawSize, g.Graphic.MatSingle);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref mode, "shaftMode", ModeOpen);
            ExposeOpening();
        }

                private void RareTick()
        {
            TickOpening();
            UpdatePower();
            if (!parent.Spawned || Closed) return;

            AtmosphereMapComponent component = AtmosphereComponentCache.Get(parent.Map);
            component?.VentShaftGas(fieldCells, Running ? 1f : 0.3f);
        }

        private void UpdatePower()
        {
            if (power == null) return;
            float draw = mode == ModeFan ? Props.fanWatts : 0f;
            if (power.PowerOutput != -draw) power.PowerOutput = -draw;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            if (modeIcons == null)
            {
                modeIcons = new Texture2D[ModeIconPaths.Length];
                for (int i = 0; i < modeIcons.Length; i++) modeIcons[i] = ContentFinder<Texture2D>.Get(ModeIconPaths[i]);
            }
            int m = Mathf.Clamp(mode, ModeClosed, ModeFan);
            var modeCommand = new Command_Action
            {
                defaultLabel = ModeLabels[m].Translate(),
                defaultDesc = "AO_ShaftModeDesc".Translate(),
                icon = modeIcons[m],
                action = () => { mode = (Mathf.Clamp(mode, ModeClosed, ModeFan) + 1) % 3; UpdatePower(); }
            };
            if (Occupied) modeCommand.Disable("AO_ShaftOccupied".Translate());
            else if (AssaultPending || jammed) modeCommand.Disable("AO_ShaftJammed".Translate());
            yield return modeCommand;
            foreach (Gizmo g in OpeningGizmos()) yield return g;
        }

        public override string CompInspectStringExtra()
        {
            string state;
            if (Closed) state = "AO_ShaftClosed".Translate();
            else if (Running) state = "AO_ShaftForced".Translate(WindSpeed.ToString("0.0"));
            else state = mode == ModeFan ? (string)"AO_ShaftNoPower".Translate() : (string)"AO_ShaftPassive".Translate();
            string opening = OpeningInspect();
            return opening.NullOrEmpty() ? state : state + "\n" + opening;
        }

                internal static IEnumerable<IntVec3> FieldCells(IntVec3 centre, Map map)
        {
            int d = LocalForcing.ShaftFieldDepth;
            CellRect fp = GenAdj.OccupiedRect(centre, Rot4.North, new IntVec2(LocalForcing.ShaftSize, LocalForcing.ShaftSize));
            for (int z = fp.minZ - d; z <= fp.maxZ + d; z++)
                for (int x = fp.minX - d; x <= fp.maxX + d; x++)
                {
                    if (fp.Contains(new IntVec3(x, 0, z))) continue;
                    IntVec3 c = new IntVec3(x, 0, z);
                    if (map == null || c.InBounds(map)) yield return c;
                }
        }
    }

        public class PlaceWorker_VentShaft : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null, Thing thing = null)
        {
            foreach (IntVec3 c in GenAdj.OccupiedRect(loc, rot, checkingDef.Size))
            {
                if (!c.InBounds(map)) return false;
                RoofDef roof = map.roofGrid.RoofAt(c);
                if (roof == null || !roof.isNatural) return "AO_ShaftNeedsRock".Translate();
            }
            return true;
        }

        public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            var field = new List<IntVec3>(CompVentShaft.FieldCells(center, map));
            CellRect fp0 = GenAdj.OccupiedRect(center, Rot4.North, new IntVec2(LocalForcing.ShaftSize, LocalForcing.ShaftSize));
            int fpMinX = fp0.minX, fpMinZ = fp0.minZ;
            GenDraw.DrawFieldEdges(field, new Color(0.6f, 0.9f, 1f, 0.5f));

            CompProperties_VentShaft props = def.GetCompProperties<CompProperties_VentShaft>();
            if (props != null && props.wellGraphic != null)
                GhostUtility.GhostGraphicFor(GraphicDatabase.Get<Graphic_Single>(props.wellGraphic.texPath, ShaderDatabase.Cutout,
                    props.wellGraphic.drawSize, Color.white), def, ghostCol)
                    .DrawFromDef(GenThing.TrueCenter(center, rot, def.Size, AltitudeLayer.MetaOverlays.AltitudeFor()), rot, def);

            GenDraw.DrawFieldEdges(field.FindAll(c => LocalForcing.IsShaftJet(c.x, c.z, fpMinX, fpMinZ)), new Color(0.3f, 1f, 1f));
        }
    }
}
