using UnityEngine;

namespace AtmosphereOverhaul.Gases
{
    public sealed class AtmosphereGasRenderSetting
    {

        public string renderMode = "VanillaGasLayer";
        public string renderTexturePath;
        public int baseQuadCount = 1;
        public float quadJitterScale = 0.5f;
        public float maxRenderDensity = 255f;
        public Color color = Color.white;
        public float drawSize = 1f;
        public float opacityFloor;
    }
}
