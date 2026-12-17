using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
        internal static class PlantShaderManager
    {
        private const string CutoutAssetSuffix = "cutoutplantwind.shader";
        private const string TransparentAssetSuffix = "transparentplantwind.shader";

        public static readonly int SwayHeadId = Shader.PropertyToID("_AOSwayHead");
        public static readonly int WindTexId = Shader.PropertyToID("_AOWindTex");
        public static readonly int WindTexScaleId = Shader.PropertyToID("_AOWindTexScale");
        public static readonly int WindParamsId = Shader.PropertyToID("_AOWindParams");
        public static readonly int WindParams2Id = Shader.PropertyToID("_AOWindParams2");
        public static readonly int WindParams3Id = Shader.PropertyToID("_AOWindParams3");
        public static readonly int WindTexPreviousId = Shader.PropertyToID("_AOWindTexPrev");
        public static readonly int WindLerpId = Shader.PropertyToID("_AOWindLerp");
        public static readonly int PhaseTexId = Shader.PropertyToID("_AOPhaseTex");

        private static readonly string[] VectorParams = { "_FallColorSource", "_FallTransitionRange" };
        private const string TextureParam = "_FallColorDestination";
        private const string IntParam = "_FallBehaviorEnabled";

        private static readonly AccessTools.FieldRef<List<Material>> PlantMaterials =
            AccessTools.StaticFieldRefAccess<List<Material>>(AccessTools.Field(typeof(WindManager), "plantMaterials"));

        private sealed class Saved
        {
            public bool HasFall;
            public Shader Original;
            public int RenderQueue;
            public Vector4[] Vectors = new Vector4[VectorParams.Length];
            public Texture Texture;
            public float IntAsFloat;
            public int Int;
        }

        private static readonly Dictionary<Material, Saved> swapped = new Dictionary<Material, Saved>();
        private static Shader cutoutShader;
        private static Shader transparentShader;
        private static bool loadAttempted;
        private static int sweptCount;

        public static bool Active { get; private set; }

                public static object PublishedOwner;

        public static bool Available { get { return cutoutShader != null && transparentShader != null; } }

                public static void SetWanted(bool wanted)
        {
            if (wanted && !Available) TryLoad();
            if (wanted && !Available) wanted = false;
            if (wanted == Active)
            {
                if (Active) SweepNewMaterials();
                return;
            }
            Active = wanted;
            List<Material> materials = PlantMaterials();
            if (Active)
            {
                sweptCount = 0;
                SweepNewMaterials();
            }
            else
            {
                RestoreAll();
                Shader.SetGlobalVector(WindTexScaleId, Vector4.zero);
                Shader.SetGlobalVector(WindParams2Id, Vector4.zero);
                PublishedOwner = null;
            }

            List<Map> maps = Find.Maps;
            if (maps != null)
                for (int i = 0; i < maps.Count; i++)
                    if (maps[i].mapDrawer != null) maps[i].mapDrawer.WholeMapChanged(MapMeshFlagDefOf.Things);
            Log.Message("[AtmosphereOverhaul] Plant wind shader " + (Active ? "ON (" + swapped.Count + " plant materials)" : "OFF (CPU sway path)") + ".");
        }

                private static void SweepNewMaterials()
        {
            List<Material> materials = PlantMaterials();
            if (materials == null || materials.Count == sweptCount) return;
            if (materials.Count < sweptCount) sweptCount = 0;
            for (int i = sweptCount; i < materials.Count; i++) Swap(materials[i]);
            sweptCount = materials.Count;
        }

                public static void OnPlantMaterialCreated(Material material)
        {
            if (Active) Swap(material);
        }

        private static void TryLoad()
        {
            if (loadAttempted) return;
            loadAttempted = true;
            AtmosphereOverhaulMod mod = LoadedModManager.GetMod<AtmosphereOverhaulMod>();
            ModContentPack content = mod != null ? mod.Content : null;
            List<AssetBundle> bundles = content != null && content.assetBundles != null ? content.assetBundles.loadedAssetBundles : null;
            if (bundles != null)
            {
                for (int b = 0; b < bundles.Count; b++)
                {
                    AssetBundle bundle = bundles[b];
                    if (bundle == null) continue;
                    string[] names = bundle.GetAllAssetNames();
                    for (int n = 0; n < names.Length; n++)
                    {
                        if (names[n].EndsWith(CutoutAssetSuffix)) cutoutShader = bundle.LoadAsset<Shader>(names[n]);
                        else if (names[n].EndsWith(TransparentAssetSuffix)) transparentShader = bundle.LoadAsset<Shader>(names[n]);
                    }
                }
            }
            if (cutoutShader != null && !cutoutShader.isSupported) cutoutShader = null;
            if (transparentShader != null && !transparentShader.isSupported) transparentShader = null;
            Log.Message("[AtmosphereOverhaul] Plant wind shader " + (Available
                ? "loaded (" + SystemInfo.graphicsDeviceType + ")."
                : "not available on " + SystemInfo.graphicsDeviceType + " (bundle missing or unsupported); using the CPU sway path."));
        }

        private static void Swap(Material material)
        {
            if (material == null || swapped.ContainsKey(material)) return;
            Shader target = material.shader == ShaderDatabase.CutoutPlant ? cutoutShader
                : material.shader == ShaderDatabase.TransparentPlant ? transparentShader : null;
            if (target == null) return;
            Saved saved = Capture(material);
            material.shader = target;
            Reapply(material, saved);
            swapped.Add(material, saved);
        }

        private static void RestoreAll()
        {
            foreach (KeyValuePair<Material, Saved> pair in swapped)
            {
                if (pair.Key == null) continue;
                pair.Key.shader = pair.Value.Original;
                Reapply(pair.Key, pair.Value);
            }
            swapped.Clear();
        }

        private static Saved Capture(Material material)
        {
            Saved saved = new Saved { Original = material.shader, RenderQueue = material.renderQueue };

            saved.HasFall = material.HasProperty(TextureParam);
            if (!saved.HasFall) return saved;
            for (int i = 0; i < VectorParams.Length; i++) saved.Vectors[i] = material.GetVector(VectorParams[i]);
            saved.Texture = material.GetTexture(TextureParam);
            saved.IntAsFloat = material.GetFloat(IntParam);
            saved.Int = material.GetInt(Shader.PropertyToID(IntParam));
            return saved;
        }

        private static void Reapply(Material material, Saved saved)
        {
            material.renderQueue = saved.RenderQueue;
            if (!saved.HasFall) return;
            for (int i = 0; i < VectorParams.Length; i++) material.SetVector(VectorParams[i], saved.Vectors[i]);
            material.SetTexture(TextureParam, saved.Texture);
            material.SetFloat(IntParam, saved.IntAsFloat);
            if (saved.Int != 0) material.SetInteger(IntParam, saved.Int);
        }

                public static void SetSwayHead(Material material, int nameId, float value)
        {
            if (Active && material != null && swapped.ContainsKey(material)) return;
            material.SetFloat(nameId, value);
        }
    }
}
