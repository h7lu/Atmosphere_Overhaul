using AtmosphereOverhaul.RimWorld;
using AtmosphereOverhaul.RimWorld.Global;
using AtmosphereOverhaul.Simulation.Global;
using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{

    [StaticConstructorOnStartup]
    [HarmonyPatch(typeof(ExpandableWorldObjectsUtility), nameof(ExpandableWorldObjectsUtility.ExpandableWorldObjectsOnGUI))]
    internal static class WeatherSystemScreenIcons
    {
        private const float IconPixels = 30f;
        private static readonly Texture2D Thunderstorm = ContentFinder<Texture2D>.Get("UI/Misc/ThunderStorm", false);
        private static readonly Texture2D Tornado = ContentFinder<Texture2D>.Get("UI/Misc/Tornado", false);

        private static void Prefix()
        {
            if (Event.current.type != EventType.Repaint || !AtmosphereOverlaySettings.ShowGlobalWeatherSystemOverlay
                || !WorldRendererUtility.WorldSelected || Find.WorldGrid?.Surface == null || PlanetLayer.Selected != Find.WorldGrid.Surface) return;
            GlobalWeatherSystems systems = GlobalAtmosphereWorldComponent.Current?.Reader?.DisplayFrame?.Weather;
            if (systems == null || systems.MarkerCount == 0) return;
            float radius = Find.WorldGrid.Surface.Radius;
            for (int i = 0; i < systems.MarkerCount; i++)
            {
                byte kind = systems.MarkerKind[i];
                Texture2D texture = kind == GlobalWeatherSystems.MarkerThunderstorm ? Thunderstorm : kind == GlobalWeatherSystems.MarkerTornado ? Tornado : null;
                if (texture == null) continue;
                float lat = systems.MarkerLatitudeRadians[i], lon = systems.MarkerLongitudeRadians[i], c = Mathf.Cos(lat);
                Vector3 position = new Vector3(c * Mathf.Sin(lon), Mathf.Sin(lat), -c * Mathf.Cos(lon)) * radius;
                if (WorldRendererUtility.HiddenBehindTerrainNow(position)) continue;
                Vector2 screen = GenWorldUI.WorldToUIPosition(position);
                GUI.DrawTexture(new Rect(screen.x - IconPixels / 2f, screen.y - IconPixels / 2f, IconPixels, IconPixels), texture);
            }
        }
    }
}
