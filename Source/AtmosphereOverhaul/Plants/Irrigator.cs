using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Pawns;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Plants
{
        public class CompProperties_Irrigator : CompProperties
    {
        public float sprayRadius = 9f;
        public float pumpRadius = 3f;
        public int sprayTicks = 300;
        public float sessionMm = 20f;
        public int checkIntervalTicks = 2000;
        public int restTicks = 300;
        public float sprayWatts = 150f;
        public float idleWatts = 10f;

        public CompProperties_Irrigator() { compClass = typeof(CompIrrigator); }
    }

    public class CompIrrigator : ThingComp
    {
        private const int SplashInterval = 10;

        private const int SectorInterval = 5;
        private const float SectorWidthDegrees = 45f;
        private const float SectorTicksPerTurn = 300f;
        private const float SplashChance = 0.6f;

        private readonly List<int> cells = new List<int>();
        private readonly List<int> detectCells = new List<int>();
        private readonly List<IntVec3> areaCells = new List<IntVec3>();
        private readonly List<float> bearings = new List<float>();
        private bool pumping;
        private bool piped;
        private int pumpCheckTick = -99999;
        private float unitDebt;
        public float thresholdFraction = 0.3f;
        private int sprayTicksLeft, restTicksLeft;

        private float headBearing;
        private static Material headMaterial;
        private string status;
        private float driestFraction = -1f;
        private static FleckDef splash;
        private readonly List<float> doses = new List<float>();
        private int dosesApplied, doseSteps;

        public CompProperties_Irrigator Props => (CompProperties_Irrigator)props;
        private CompPowerTrader Power => parent.GetComp<CompPowerTrader>();
        private CompRefuelable Tank => parent.GetComp<CompRefuelable>();
        private CompFlickable Flick => parent.GetComp<CompFlickable>();

        public bool Spraying => sprayTicksLeft > 0;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            RefreshArea();
            CheckPump();
        }

                private void RefreshArea()
        {
            cells.Clear(); detectCells.Clear(); areaCells.Clear(); bearings.Clear();
            Map map = parent.Map;
            IntVec3 origin = parent.Position;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(origin, Props.sprayRadius, true))
            {
                if (!c.InBounds(map) || c == origin || c.Impassable(map)) continue;
                if (!GenSight.LineOfSight(origin, c, map, true)) continue;
                int i = map.cellIndices.CellToIndex(c);
                cells.Add(i);
                areaCells.Add(c);
                bearings.Add(Mathf.Repeat(Mathf.Atan2(c.x - origin.x, c.z - origin.z) * Mathf.Rad2Deg, 360f));
                if (map.zoneManager.ZoneAt(c) is Zone_Growing zone && WateringToggle.Allowed(zone)) detectCells.Add(i);
            }
        }

        private void CheckPump()
        {
            pumpCheckTick = Find.TickManager.TicksGame;
            pumping = false;
            Map map = parent.Map;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(parent.Position, Props.pumpRadius, true))
                if (c.InBounds(map) && DrinkSpots.DrinkableAt(c, map)) { pumping = true; return; }
        }

        public override void CompTick()
        {
            base.CompTick();
            if (!parent.Spawned) return;
            if (sprayTicksLeft > 0)
            {
                sprayTicksLeft--;
                headBearing = SectorCentre();
                if (sprayTicksLeft % SectorInterval == 0) Splash();
                if (parent.IsHashIntervalTick(SplashInterval)) ApplyDoses(1);
                if (sprayTicksLeft == 0) { ApplyDoses(doseSteps - dosesApplied); SetPower(false); restTicksLeft = Props.restTicks; }
            }
            else if (restTicksLeft > 0) restTicksLeft--;
            if (!parent.IsHashIntervalTick(Mathf.Max(1, Props.checkIntervalTicks))) return;
            if (Find.TickManager.TicksGame - pumpCheckTick >= GenDate.TicksPerHour) CheckPump();
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(parent.Map);
            bool on = soil != null && soil.Active && (Power == null || Power.PowerOn) && (Flick == null || Flick.SwitchIsOn);
            if (!on) { status = null; if (sprayTicksLeft == 0) SetPower(false); return; }
            if (sprayTicksLeft > 0 || restTicksLeft > 0) return;
            RefreshArea();

            bool dry = false;
            float driest = 1f;
            for (int k = 0; k < detectCells.Count; k++)
            {
                int i = detectCells[k];
                float cap = soil.CapacityMm(i);
                if (cap <= 0f) continue;
                float fraction = soil.HeldMm(i) / cap;
                if (fraction < driest) driest = fraction;
                if (fraction < thresholdFraction) dry = true;
            }
            driestFraction = detectCells.Count > 0 ? driest : -1f;
            if (detectCells.Count == 0) { status = "AO_IrrigatorNoZone".Translate(); SetPower(false); return; }

            float needed = 0f;
            for (int k = 0; k < cells.Count; k++)
            {
                int i = cells[k];
                float cap = soil.CapacityMm(i);
                if (cap > 0f) needed += Mathf.Clamp(cap - soil.HeldMm(i), 0f, Props.sessionMm);
            }
            if (!dry || needed <= 0.01f) { status = null; SetPower(false); return; }

            CompRefuelable tank = Tank;
            float pipeKg = !pumping && HydrationHooks.PipeWaterKg != null ? HydrationHooks.PipeWaterKg(parent) : -1f;
            piped = pipeKg > WaterMath.KgPerUnit;
            float available = pumping || (tank == null && !piped) ? float.MaxValue
                : piped ? pipeKg / WaterMath.KgPerUnit * WorkGiver_WaterPlants.MmPerUnit
                : tank.Fuel * WorkGiver_WaterPlants.MmPerUnit;
            if (available <= 0.01f) { status = "AO_IrrigatorTankEmpty".Translate(); SetPower(false); return; }
            status = null;

            float share = Mathf.Min(1f, available / needed);
            doses.Clear();
            for (int k = 0; k < cells.Count; k++)
            {
                int i = cells[k];
                float cap = soil.CapacityMm(i);
                doses.Add(cap > 0f ? Mathf.Clamp(cap - soil.HeldMm(i), 0f, Props.sessionMm) * share : 0f);
            }
            doseSteps = Mathf.Max(1, Props.sprayTicks / SplashInterval);
            dosesApplied = 0;
            sprayTicksLeft = Props.sprayTicks;
            SetPower(true);
        }

                private void ApplyDoses(int steps)
        {
            if (steps <= 0 || doses.Count != cells.Count || dosesApplied >= doseSteps) return;
            steps = Mathf.Min(steps, doseSteps - dosesApplied);
            dosesApplied += steps;
            SoilWaterMapComponent soil = SoilWaterMapComponent.For(parent.Map);
            if (soil == null) return;
            float fraction = steps / (float)doseSteps, usedMm = 0f;
            for (int k = 0; k < cells.Count; k++)
                if (doses[k] > 0f) usedMm += soil.AddWater(cells[k], doses[k] * fraction);
            if (pumping) return;
            if (piped && HydrationHooks.DrawPipeWater != null)
            {
                HydrationHooks.DrawPipeWater(parent, usedMm / WorkGiver_WaterPlants.MmPerUnit * WaterMath.KgPerUnit);
                return;
            }
            CompRefuelable tank = Tank;
            if (tank == null) return;
            unitDebt += usedMm / WorkGiver_WaterPlants.MmPerUnit;
            float whole = Mathf.Min(tank.Fuel, Mathf.Floor(unitDebt + 1e-3f));
            if (whole > 0f) { tank.ConsumeFuel(whole); unitDebt = Mathf.Max(0f, unitDebt - whole); }
        }

                private void Splash()
        {
            if (splash == null) splash = DefDatabase<FleckDef>.GetNamedSilentFail("GroundWaterSplash");
            if (splash == null) return;
            Map map = parent.Map;
            float elapsed = Props.sprayTicks - sprayTicksLeft;
            float centre = SectorCentre();
            for (int k = 0; k < cells.Count; k++)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(centre, bearings[k])) > SectorWidthDegrees * 0.5f) continue;
                if (!Rand.Chance(SplashChance)) continue;
                IntVec3 c = map.cellIndices.IndexToCell(cells[k]);
                Vector3 at = c.ToVector3Shifted() + new Vector3(Rand.Range(-0.45f, 0.45f), 0f, Rand.Range(-0.45f, 0.45f));
                FleckMaker.Static(at, map, splash, Rand.Range(0.35f, 0.6f));
            }
        }

        private void SetPower(bool spraying)
        {
            CompPowerTrader power = Power;
            if (power != null && power.PowerOn) power.PowerOutput = -(spraying ? Props.sprayWatts : Props.idleWatts);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer) yield break;
            yield return new GasSliderGizmo("AO_IrrigatorThresholdTitle".Translate(), "AO_IrrigatorThresholdTip".Translate(),
                () => thresholdFraction, v => thresholdFraction = Mathf.Round(v * 20f) / 20f,
                () => "AO_IrrigatorThresholdBar".Translate(thresholdFraction.ToStringPercent("0")));
        }

        public override string CompInspectStringExtra()
        {
            bool pipes = !pumping && HydrationHooks.PipeWaterKg != null && HydrationHooks.PipeWaterKg(parent) >= 0f;
            string source = pumping ? "AO_IrrigatorPumping".Translate().Resolve()
                : pipes ? "AO_IrrigatorPipes".Translate().Resolve()
                : "AO_IrrigatorTank".Translate().Resolve();
            string line = "AO_IrrigatorThresholdInspect".Translate(thresholdFraction.ToStringPercent("0"),
                driestFraction >= 0f ? driestFraction.ToStringPercent("0") : "?").Resolve();
            if (Spraying) line += "\n" + "AO_IrrigatorSpraying".Translate().Resolve();
            if (status != null) line += "\n" + status;
            return source + "\n" + line;
        }

                private float SectorCentre() => Mathf.Repeat((Props.sprayTicks - sprayTicksLeft) * 360f / SectorTicksPerTurn, 360f);

                public override void PostDraw()
        {
            base.PostDraw();
            if (headMaterial == null) headMaterial = MaterialPool.MatFrom("Things/Buildings/SprayIrrigator_head", ShaderDatabase.Cutout);
            Vector3 pos = parent.DrawPos;
            pos.y = AltitudeLayer.BuildingOnTop.AltitudeFor();
            float size = parent.def.graphicData != null ? parent.def.graphicData.drawSize.x : 1f;
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.AngleAxis(headBearing - 90f, Vector3.up), new Vector3(size, 1f, size)), headMaterial, 0);
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            PlaceWorker_IrrigatorRanges.DrawRings(parent.Position, Props);
            if (areaCells.Count > 0) GenDraw.DrawFieldEdges(areaCells, PlaceWorker_IrrigatorRanges.PumpRingColor);
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref unitDebt, "aoUnitDebt", 0f);
            Scribe_Values.Look(ref thresholdFraction, "thresholdFraction", 0.3f);
            Scribe_Values.Look(ref sprayTicksLeft, "sprayTicksLeft", 0);
            Scribe_Values.Look(ref headBearing, "headBearing", 0f);
            Scribe_Values.Look(ref restTicksLeft, "restTicksLeft", 0);
        }
    }

        public class PlaceWorker_IrrigatorRanges : PlaceWorker
    {
        public static readonly Color PumpRingColor = new Color(0.2f, 0.85f, 1f);

        public static void DrawRings(IntVec3 center, CompProperties_Irrigator props)
        {
            GenDraw.DrawRadiusRing(center, props.sprayRadius);
            GenDraw.DrawRadiusRing(center, props.pumpRadius, PumpRingColor);
        }

        public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            CompProperties_Irrigator props = def.GetCompProperties<CompProperties_Irrigator>();
            if (props != null) DrawRings(center, props);
        }
    }
}
