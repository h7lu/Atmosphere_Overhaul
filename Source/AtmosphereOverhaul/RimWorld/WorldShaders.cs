using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{

    internal static class WorldShaders
    {
        private const string CloudLitAssetSuffix = "worldcloudlit.shader";
        private static bool loadAttempted;
        private static Shader cloudLit;

        public static Shader CloudLit
        {
            get
            {
                if (!loadAttempted) Load();
                return cloudLit;
            }
        }

        private static void Load()
        {
            loadAttempted = true;
            AtmosphereOverhaulMod mod = LoadedModManager.GetMod<AtmosphereOverhaulMod>();
            List<AssetBundle> bundles = mod?.Content?.assetBundles?.loadedAssetBundles;
            if (bundles != null)
                foreach (AssetBundle bundle in bundles)
                {
                    if (bundle == null) continue;
                    foreach (string name in bundle.GetAllAssetNames())
                        if (name.EndsWith(CloudLitAssetSuffix)) cloudLit = bundle.LoadAsset<Shader>(name);
                }
            if (cloudLit != null && !cloudLit.isSupported) cloudLit = null;
            Log.Message("[AtmosphereOverhaul] World cloud lighting shader " + (cloudLit != null
                ? "loaded (" + SystemInfo.graphicsDeviceType + ")." : "not available; clouds keep the unlit vanilla material."));
        }
    }
}
