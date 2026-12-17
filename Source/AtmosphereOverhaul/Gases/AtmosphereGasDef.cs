using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Gases
{
    public sealed class AtmosphereGasDef : Def
    {
        public AtmosphereGasRenderSetting renderSetting = new AtmosphereGasRenderSetting();
        public AtmosphereGasTransferSetting AO_transferSetting = new AtmosphereGasTransferSetting();
        public AtmosphereGasStorageMode storageMode = AtmosphereGasStorageMode.ManagedScalar;
        public GasType backingVanillaGasType = GasType.BlindSmoke;
        public float maxDensity = 255f;
        public float activeThreshold = 0.01f;
        public float shootObscuranceFactor;
        public bool blocksVision;

        public float harmfulDensity;
        public StatDef exposureStat;

        public float densityContrast = 1f;

                public static float DensityScale(float density01, float contrast)
        {
            return Mathf.Max(0f, 1f + contrast * (Mathf.Clamp01(density01) - 0.5f));
        }
        public bool requiresBiotech;
        public bool requiresAnomaly;
        public List<string> workerClasses;
        public List<AtmosphereGasWorkerDef> workers;

        public bool IsAvailableInCurrentGame
        {
            get
            {
                if (requiresBiotech && !ModsConfig.BiotechActive)
                {
                    return false;
                }

                if (requiresAnomaly && !ModsConfig.AnomalyActive)
                {
                    return false;
                }

                return true;
            }
        }
    }

    public sealed class AtmosphereGasWorkerDef
    {
        public string Class;
    }
}
