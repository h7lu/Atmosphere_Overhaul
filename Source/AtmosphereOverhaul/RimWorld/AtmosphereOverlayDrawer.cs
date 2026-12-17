using AtmosphereOverhaul.Simulation;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class AtmosphereOverlayDrawer : ICellBoolGiver
    {
        private const float BaseOverlayOpacity = 0.5f;
        private const int RenderQueue = 3610;

        private readonly Map map;
        private readonly AtmosphereMapComponent component;
        private readonly AtmosphereOverlayLayer layer;
        private CellBoolDrawer drawer;

        public AtmosphereOverlayDrawer(Map map, AtmosphereMapComponent component, AtmosphereOverlayLayer layer)
        {
            this.map = map;
            this.component = component;
            this.layer = layer;
        }

        public Color Color
        {
            get { return Color.white; }
        }

        private CellBoolDrawer Drawer
        {
            get
            {
                if (drawer == null)
                {
                    drawer = new CellBoolDrawer(this, map.Size.x, map.Size.z, RenderQueue, OverlayOpacityForLayer());
                }

                return drawer;
            }
        }

        public void MarkForDraw()
        {
            Drawer.MarkForDraw();
        }

        public void Update()
        {
            Drawer.CellBoolDrawerUpdate();
        }

        public void SetDirty()
        {
            if (drawer != null)
            {
                drawer.SetDirty();
            }
        }

        public bool GetCellBool(int index)
        {
            if (map.fogGrid.IsFogged(index))
            {
                return false;
            }

            LocalAtmosphereSample sample;
            if (!component.TryGetSample(index, out sample))
            {
                return false;
            }

            return sample.ObstacleMask > 0.5f;
        }

        public Color GetCellExtraColor(int index)
        {
            LocalAtmosphereSample sample;
            if (!component.TryGetSample(index, out sample))
            {
                return Color.clear;
            }

            switch (layer)
            {
                case AtmosphereOverlayLayer.Humidity:
                    return AtmosphereColorUtility.HumidityColor(sample.Moisture);
                case AtmosphereOverlayLayer.AirPressure:
                    return AtmosphereColorUtility.PressureColor(AtmosphereColorUtility.PressurePascalsFromSolver(sample.Pressure), map);
                case AtmosphereOverlayLayer.Wind:
                    return AtmosphereColorUtility.WindSpeedColor(WindSpeed(sample));
                case AtmosphereOverlayLayer.Oxygen:
                    return AtmosphereColorUtility.OxygenColor(sample.OxygenPercent);
                case AtmosphereOverlayLayer.GroundTemperature:
                {

                    float ground;
                    if (!component.TryGetGroundTemperature(map.cellIndices.IndexToCell(index), out ground)) return Color.clear;
                    return AtmosphereColorUtility.TemperatureColor(ground, map);
                }
                case AtmosphereOverlayLayer.FeelsLikeTemperature:
                {

                    float feels;
                    if (!FeelsLikeTemperature.TryGet(component, index, out feels)) return Color.clear;
                    return AtmosphereColorUtility.TemperatureColor(feels, map);
                }
                case AtmosphereOverlayLayer.SoilWater:
                {

                    Plants.SoilWaterMapComponent soilComp = Plants.SoilWaterMapComponent.For(map);
                    if (soilComp == null || soilComp.CapacityMm(index) <= 0f) return Color.clear;
                    return SoilWaterColor(soilComp.HeldMm(index));
                }
                default:
                    return Color.white;
            }
        }

        private static readonly float[] SoilStops = { 0f, 20f, 50f, 100f, 140f };
        private static readonly Color[] SoilColors =
        {
            new Color(0.45f, 0.28f, 0.12f),
            new Color(0.78f, 0.66f, 0.42f),
            new Color(0.25f, 0.65f, 0.6f),
            new Color(0.15f, 0.4f, 0.85f),
            new Color(0.05f, 0.12f, 0.55f)
        };

        public static Color SoilWaterColor(float mm)
        {
            if (mm <= SoilStops[0]) return SoilColors[0];
            for (int k = 1; k < SoilStops.Length; k++)
                if (mm <= SoilStops[k])
                    return Color.Lerp(SoilColors[k - 1], SoilColors[k], Mathf.InverseLerp(SoilStops[k - 1], SoilStops[k], mm));
            return SoilColors[SoilColors.Length - 1];
        }

        private static float WindSpeed(LocalAtmosphereSample sample)
        {
            return Mathf.Sqrt(sample.VelocityX * sample.VelocityX + sample.VelocityZ * sample.VelocityZ);
        }

        private float OverlayOpacityForLayer()
        {
            switch (layer)
            {
                case AtmosphereOverlayLayer.AirPressure:
                    return BaseOverlayOpacity * 0.5f;
                case AtmosphereOverlayLayer.Wind:
                    return BaseOverlayOpacity * 0.6f;
                case AtmosphereOverlayLayer.Humidity:
                    return BaseOverlayOpacity * 0.6f;
                case AtmosphereOverlayLayer.Oxygen:
                    return BaseOverlayOpacity * 0.5f;
                default:
                    return BaseOverlayOpacity;
            }
        }
    }
}
