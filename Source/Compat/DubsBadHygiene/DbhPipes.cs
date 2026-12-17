using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using DubsBadHygiene;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.DBH
{
        public static class DbhPipes
    {
        public static bool Connected(CompPipe pipe)
        {
            return pipe != null && pipe.pipeNet != null && pipe.pipeNet.PipedThings.Count > 1;
        }

                public static CompPipe WaterPipe(Thing t)
        {
            if (!(t is ThingWithComps twc)) return null;
            List<ThingComp> comps = twc.AllComps;
            for (int i = 0; i < comps.Count; i++)
                if (comps[i] is CompPipe p && p.mode == PipeType.Sewage) return p;
            return null;
        }

                public static float PipeWaterKg(Thing t)
        {
            if (Settings.LiteMode) return -1f;
            CompPipe pipe = WaterPipe(t);
            return Connected(pipe) ? pipe.pipeNet.WaterStorage : -1f;
        }

        public static void DrawPipeWater(Thing t, float kg)
        {
            CompPipe pipe = WaterPipe(t);
            if (kg <= 0f || !Connected(pipe)) return;
            float take = Mathf.Min(kg, pipe.pipeNet.WaterStorage);
            if (take > 0f) pipe.pipeNet.PullWater(take, out _);
        }

                public static float TankKg(Thing t)
        {
            CompWaterStorage s = t != null ? t.TryGetComp<CompWaterStorage>() : null;
            return s != null ? s.WaterStorage : -1f;
        }

        public static void SetTankKg(Thing t, float kg)
        {
            CompWaterStorage s = t != null ? t.TryGetComp<CompWaterStorage>() : null;
            if (s != null) s.WaterStorage = Mathf.Clamp(kg, 0f, s.Props.WaterStorageCap);
        }

                public static float PipeWaterOut(Thing machine, float kg)
        {
            if (kg <= 0f || Settings.LiteMode) return kg;
            CompPipe pipe = WaterPipe(machine);
            if (!Connected(pipe)) return kg;
            CompWaterStorage own = machine.TryGetComp<CompWaterStorage>();
            if (own != null)
            {
                float add = Mathf.Min(kg, own.space);
                own.WaterStorage += add;
                kg -= add;
                if (own is CompCondensateStorage) own.WaterQuality = ContaminationLevel.Treated;
            }
            if (kg > 0.001f) kg = pipe.pipeNet.PushWater(kg);
            return kg;
        }
    }

        public sealed class CompCondensateStorage : CompWaterStorage
    {
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            WaterQuality = ContaminationLevel.Treated;
        }

        public override void CompTick()
        {
            if (WaterStorage > Props.WaterStorageCap) WaterStorage = Props.WaterStorageCap;
            if (WaterStorage < 0f || float.IsNaN(WaterStorage)) WaterStorage = 0f;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            yield break;
        }
    }

    public sealed class CompProperties_PipeFedWater : CompProperties
    {
                public float litresPerHour = 10f;
                public float exposureDrinksPerHour = 1f;
                public float exposureRadius = 4f;

        public CompProperties_PipeFedWater() { compClass = typeof(CompPipeFedWater); }
    }

        public sealed class CompPipeFedWater : ThingComp
    {
        public ContaminationLevel quality = ContaminationLevel.Untreated;
        private const int Interval = 250;

        public CompProperties_PipeFedWater Props => (CompProperties_PipeFedWater)props;

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref quality, "aoTankQuality", ContaminationLevel.Untreated);
        }

        public override void CompTick()
        {
            if (parent.IsHashIntervalTick(Interval)) Run();
        }

        public override void CompTickRare()
        {
            Run();
        }

                public void Added(ContaminationLevel q, bool wasEmpty)
        {
            quality = wasEmpty ? q : DbhCompat.Worse(quality, q);
        }

        private void Run()
        {
            if (!parent.Spawned) return;
            CompRefuelable tank = parent.GetComp<CompRefuelable>();
            if (tank == null) return;
            Refill(tank);
            Exposure(tank);
        }

        private void Refill(CompRefuelable tank)
        {
            if (Settings.LiteMode) return;
            CompPipe pipe = DbhPipes.WaterPipe(parent);
            if (!DbhPipes.Connected(pipe)) return;
            float roomUnits = tank.Props.fuelCapacity - tank.Fuel;
            if (roomUnits < 1f) return;
            float litres = Mathf.Min(roomUnits * WaterMath.KgPerUnit, Props.litresPerHour * Interval / GenDate.TicksPerHour);
            litres = Mathf.Min(litres, pipe.pipeNet.WaterStorage);
            if (litres < 0.01f) return;
            bool wasEmpty = tank.Fuel < 0.01f;
            if (!pipe.pipeNet.PullWater(litres, out ContaminationLevel q)) return;
            Added(q, wasEmpty);
            tank.Refuel(litres / WaterMath.KgPerUnit);
        }

        private void Exposure(CompRefuelable tank)
        {
            if (quality == ContaminationLevel.Treated || tank.Fuel <= 0f) return;
            CompHumidifier humidifier = parent.GetComp<CompHumidifier>();
            if (humidifier != null && !humidifier.IsRunning) return;
            float perDrink = quality == ContaminationLevel.Contaminated ? 0.5f : 0.002f;
            float chance = perDrink * DbhCompat.ContaminationChance * Props.exposureDrinksPerHour * Interval / GenDate.TicksPerHour;
            if (chance <= 0f) return;
            Map map = parent.Map;
            Room room = parent.GetRoom();
            bool indoors = room != null && !room.PsychologicallyOutdoors;
            float rSq = Props.exposureRadius * Props.exposureRadius;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p.Dead || p.AnimalOrWildMan() || !p.RaceProps.IsFlesh) continue;
                if (indoors ? p.GetRoom() != room : (p.Position - parent.Position).LengthHorizontalSquared > rSq) continue;
                if (Rand.Chance(chance)) SanitationUtil.GiveNastyGutBug(p, quality, 1f, false);
            }
        }

        public override string CompInspectStringExtra()
        {
            return "AO_DBH_TankQuality".Translate(DbhWaterQuality.Label(quality));
        }
    }

        [HarmonyPatch(typeof(CompWaterStorage), nameof(CompWaterStorage.drain))]
    internal static class CompWaterStorage_Drain_WaterUnitsPatch
    {
        public const int MaxStacks = 10;

        public struct State
        {
            public float litres;
            public ContaminationLevel quality;
        }

        public static void Prefix(CompWaterStorage __instance, out State __state)
        {
            __state = new State { litres = __instance.WaterStorage, quality = __instance.WaterQuality };
        }

        public static void Postfix(CompWaterStorage __instance, State __state)
        {
            ThingDef water = AO_WaterDefOf.AO_Water;
            Thing tank = __instance.parent;
            if (water == null || tank == null || !tank.Spawned) return;
            int units = Mathf.FloorToInt(__state.litres / WaterMath.KgPerUnit + 1e-4f);
            for (int s = 0; s < MaxStacks && units > 0; s++)
            {
                Thing stack = ThingMaker.MakeThing(water);
                stack.stackCount = Mathf.Min(units, water.stackLimit);
                DbhWaterQuality.Set(stack, __state.quality);
                int placing = stack.stackCount;
                if (!GenPlace.TryPlaceThing(stack, tank.Position, tank.Map, ThingPlaceMode.Near))
                {
                    if (!stack.Destroyed) stack.Destroy();
                    break;
                }
                units -= placing;
            }
        }
    }

        [HarmonyPatch(typeof(CompRefuelable), nameof(CompRefuelable.Refuel), new[] { typeof(List<Thing>) })]
    internal static class CompRefuelable_Refuel_DbhQualityPatch
    {
        public static void Prefix(CompRefuelable __instance, List<Thing> fuelThings)
        {
            CompPipeFedWater fed = __instance.parent.GetComp<CompPipeFedWater>();
            if (fed == null || fuelThings == null || fuelThings.Count == 0) return;
            ContaminationLevel q = ContaminationLevel.Treated;
            for (int i = 0; i < fuelThings.Count; i++) q = DbhCompat.Worse(q, DbhWaterQuality.Of(fuelThings[i]));
            fed.Added(q, __instance.Fuel < 0.01f);
        }
    }
}
