using System.Collections.Generic;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        private AtmosphereOverlayDrawer soilWaterOverlayDrawer;

                internal float LatentHeatPerVaporUnit => settings != null ? settings.LatentHeatPerUnit : 2.5f;

                internal void EnqueuePlantFluxBatch(List<int> touched, float[] oxygen, float[] vapor, float[] temperature)
        {
            int size = engine != null ? engine.Size : 0;
            if (size <= 0) return;
            lock (incomingDeltasLock)
            {
#if !RW17
                EnsureBufferLocked(ref incomingOxygenDeltas, size);
#endif
                EnsureBufferLocked(ref incomingMoistureDeltas, size);
                EnsureIncomingTemperatureDeltaBufferLocked(size);
                for (int k = 0; k < touched.Count; k++)
                {
                    int i = touched[k];
                    if ((uint)i < (uint)size)
                    {
#if RW17
                        QueueOxygenDeltaLocked(i, oxygen[i], size);
#else
                        incomingOxygenDeltas[i] += oxygen[i];
#endif
                        incomingMoistureDeltas[i] += vapor[i];
                        incomingTemperatureDeltas[i] += temperature[i];
                    }
                    oxygen[i] = 0f;
                    vapor[i] = 0f;
                    temperature[i] = 0f;
                }
            }
            touched.Clear();
        }

        internal void SetSoilOverlayDirty()
        {
            if (AtmosphereOverlaySettings.ShowSoilWaterOverlay) soilWaterOverlayDrawer?.SetDirty();
        }

        private void DrawSoilWaterOverlay()
        {
            if (!AtmosphereOverlaySettings.ShowSoilWaterOverlay) return;
            if (soilWaterOverlayDrawer == null) soilWaterOverlayDrawer = new AtmosphereOverlayDrawer(map, this, AtmosphereOverlayLayer.SoilWater);
            soilWaterOverlayDrawer.MarkForDraw();
            soilWaterOverlayDrawer.Update();
        }
    }
}
