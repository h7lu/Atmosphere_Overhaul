using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{
        public sealed class CompProperties_TurbineRotor : CompProperties
    {
        public CompProperties_TurbineRotor() { compClass = typeof(CompTurbineRotor); }
    }

    public sealed class CompTurbineRotor : ThingComp
    {
        private float first, second, target;
        private bool known;

                public float Adapted => second;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (!respawningAfterLoad && !known) { known = true; first = second = target = 0f; }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref known, "rotorKnown");
            Scribe_Values.Look(ref first, "rotorFirst");
            Scribe_Values.Look(ref second, "rotorSecond");
            Scribe_Values.Look(ref target, "rotorTarget");
        }

        public void SetTarget(float wind)
        {
            if (!known) { known = true; first = second = wind; }
            target = wind;
        }

                public void Step()
        {
            float alpha = 1f - Mathf.Exp(-1f / WindTurbineAtmosphere.RotorLagTicks);
            first += (target - first) * alpha;
            second += (first - second) * alpha;
        }
    }

    [StaticConstructorOnStartup]
    public static class TurbineRotorInjection
    {
        static TurbineRotorInjection()
        {
            List<ThingDef> defs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < defs.Count; i++)
            {
                ThingDef def = defs[i];
                if (def.comps == null || def.HasComp(typeof(CompTurbineRotor))) continue;
                bool turbine = false;
                for (int k = 0; k < def.comps.Count; k++) if (def.comps[k].compClass == typeof(CompPowerPlantWind)) turbine = true;
                if (!turbine) continue;
                var props = new CompProperties_TurbineRotor();
                def.comps.Add(props);
                props.ResolveReferences(def);
            }
        }
    }
}
