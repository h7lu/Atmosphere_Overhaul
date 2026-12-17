using System.Collections.Generic;
using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.Simulation;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Buildings
{

    public sealed class CompProperties_AirVent : CompProperties
    {
        public float maxSpeedLimit = 20f;
        public float defaultSpeedLimit = 10f;
                public bool openWhileFanRuns = false;

        public CompProperties_AirVent() { compClass = typeof(CompAirVent); }
    }

    public sealed class CompAirVent : ThingComp
    {
        public float speedLimit = -1f;
        private CompProperties_AirVent Props { get { return (CompProperties_AirVent)props; } }

                public float SpeedLimit { get { return speedLimit < 0f ? Props.defaultSpeedLimit : speedLimit; } }

                public bool IsOpen
        {
            get
            {
                if (SpeedLimit <= 0f) return false;
                if (Props.openWhileFanRuns)
                {
                    CompSingleFieldFan fan = parent.GetComp<CompSingleFieldFan>();
                    return fan != null && fan.IsRunning;
                }
                return FlickUtility.WantsToBeOn(parent);
            }
        }

        internal void NotifyOpenChanged() { MarkDirty(); }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref speedLimit, "airVentSpeedLimit", -1f);
        }

        public override void ReceiveCompSignal(string signal)
        {
            if (signal == "FlickedOn" || signal == "FlickedOff") MarkDirty();
        }

        private void MarkDirty()
        {
            var owner = parent.Map?.GetComponent<AtmosphereMapComponent>();
#if RW17
            if (owner != null && owner.RecordRecoveryVent(this)) return;
#endif
            owner?.MarkCachedMapDataDirty();
        }

                public float MaxSpeedLimit { get { return Props.maxSpeedLimit; } }

                public void ApplySpeedLimit(float metresPerSecond)
        {
            if (float.IsNaN(metresPerSecond) || float.IsInfinity(metresPerSecond)) return;
            speedLimit = Mathf.Clamp(metresPerSecond, 0f, Props.maxSpeedLimit);
            MarkDirty();
        }

        private void SetSpeedLimit(float value)
        {
            float next = Mathf.Clamp(Mathf.Round(value * 2f) / 2f, 0f, Props.maxSpeedLimit);
            if (next == SpeedLimit) return;
            speedLimit = next;

            MarkDirty();
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != Faction.OfPlayer || Props.openWhileFanRuns) yield break;
            float max = Props.maxSpeedLimit;
            yield return new GasSliderGizmo("AO_VentSpeedTitle".Translate(), "AO_VentSpeedTip".Translate(max.ToString("0")),
                () => SpeedLimit / max, v => SetSpeedLimit(v * max),
                () => SpeedLimit > 0f ? "AO_VentSpeedBar".Translate(SpeedLimit.ToString("0.#")).ToString() : "AO_VentSpeedClosed".Translate().ToString());
        }

        public override string CompInspectStringExtra()
        {
            if (Props.openWhileFanRuns) return null;
            if (!IsOpen) return "AO_VentAirClosed".Translate();
            float flow = 0f;
            AtmosphereMapComponent component = parent.Map?.GetComponent<AtmosphereMapComponent>();
            LocalAtmosphereSample sample;
            if (component != null && component.TryGetSample(parent.Position, out sample))
                flow = Mathf.Sqrt(sample.VelocityX * sample.VelocityX + sample.VelocityZ * sample.VelocityZ);
            return "AO_VentAirOpen".Translate(flow.ToString("0.0"), SpeedLimit.ToString("0.#"));
        }
    }
}
