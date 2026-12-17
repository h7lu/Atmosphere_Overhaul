using System;
using AtmosphereOverhaul.Simulation.Global;
using Verse;

namespace AtmosphereOverhaul.RimWorld.Global
{
    public sealed class GlobalAtmosphereFrameSnapshot : IExposable
    {
        private int frameTick;
        private int tileCount;
        private GlobalClimateEngineMode engineMode;
        private int engineSimulationTick;
        private byte[] engineCheckpoint;
        private string engineStatus;

        private byte[] groundTemperature;
        private byte[] groundHeat;
        private byte[] oceanCurrentHeat;
        private byte[] lowerTemperature;
        private byte[] lowerHumidity;
        private byte[] lowerSpecificHumidity;
        private ushort[] lowerPressure;
        private byte[] lowerMassAnomaly;
        private byte[] lowerWindEast;
        private byte[] lowerWindNorth;
        private byte[] lowerVorticity;
        private byte[] upperTemperature;
        private byte[] upperHumidity;
        private byte[] upperSpecificHumidity;
        private ushort[] upperPressure;
        private ushort[] height500Meters;
        private byte[] upperMassAnomaly;
        private byte[] upperWindEast;
        private byte[] upperWindNorth;
        private byte[] cloudCoverage;
        private byte[] cloudWater;
        private byte[] upperCloudWater;
        private byte[] frontStrength;
        private byte[] subgridEddyEnergy;
        private byte[] precipitation;
        private byte[] seaIceCover, seaIceThicknessDm;
        private byte[] weatherSystems;
        private bool hasLayerData;
        private byte[] layerTemperature, layerHumidity, layerWindEast, layerWindNorth, layerCloudWater;
        private ushort[] layerPressure;

        public GlobalAtmosphereFrameSnapshot()
        {
        }
        public bool RequiresFullState { get { return engineMode == GlobalClimateEngineMode.GpuAutodrive; } }

        private GlobalAtmosphereFrameSnapshot(GlobalAtmosphereFrame frame)
        {
            frameTick = frame.FrameTick;
            tileCount = frame.TileCount;
            engineMode = frame.EngineMode; engineSimulationTick = frame.EngineSimulationTick;
            engineCheckpoint = frame.EngineCheckpoint; engineStatus = frame.EngineStatus;

            groundTemperature = Copy(frame.GroundTemperature);
            groundHeat = Copy(frame.GroundHeat);
            oceanCurrentHeat = Copy(frame.OceanCurrentHeat);
            lowerTemperature = Copy(frame.LowerTemperature);
            lowerHumidity = Copy(frame.LowerHumidity);
            lowerSpecificHumidity = Copy(frame.LowerSpecificHumidity);
            lowerPressure = Copy(frame.LowerPressure);
            lowerMassAnomaly = Copy(frame.LowerMassAnomaly);
            lowerWindEast = Copy(frame.LowerWindEast);
            lowerWindNorth = Copy(frame.LowerWindNorth);
            lowerVorticity = Copy(frame.LowerVorticity);
            upperTemperature = Copy(frame.UpperTemperature);
            upperHumidity = Copy(frame.UpperHumidity);
            upperSpecificHumidity = Copy(frame.UpperSpecificHumidity);
            upperPressure = Copy(frame.UpperPressure);
            height500Meters = Copy(frame.Height500Meters);
            upperMassAnomaly = Copy(frame.UpperMassAnomaly);
            upperWindEast = Copy(frame.UpperWindEast);
            upperWindNorth = Copy(frame.UpperWindNorth);
            cloudCoverage = Copy(frame.CloudCoverage);
            cloudWater = Copy(frame.CloudWater);
            upperCloudWater = Copy(frame.UpperCloudWater);
            frontStrength = Copy(frame.FrontStrength);
            subgridEddyEnergy = Copy(frame.SubgridEddyEnergy);
            precipitation = Copy(frame.Precipitation);
            seaIceCover = Copy(frame.SeaIceCover); seaIceThicknessDm = Copy(frame.SeaIceThicknessDm);
            weatherSystems = frame.Weather?.Serialize();
            hasLayerData = frame.HasLayerData;
            if (hasLayerData)
            {
                layerTemperature = Copy(frame.LayerTemperature); layerHumidity = Copy(frame.LayerHumidity);
                layerPressure = Copy(frame.LayerPressure); layerWindEast = Copy(frame.LayerWindEast);
                layerWindNorth = Copy(frame.LayerWindNorth); layerCloudWater = Copy(frame.LayerCloudWater);
            }
        }

        public static GlobalAtmosphereFrameSnapshot FromFrame(GlobalAtmosphereFrame frame)
        {
            return frame != null ? new GlobalAtmosphereFrameSnapshot(frame) : null;
        }

        public bool TryCreateFrame(out GlobalAtmosphereFrame frame)
        {
            frame = null;
            if (tileCount <= 0 || !HasExpectedLength())
            {
                return false;
            }

            frame = new GlobalAtmosphereFrame(frameTick, tileCount);
            frame.EngineMode = engineMode;
            frame.EngineSimulationTick = engineMode == GlobalClimateEngineMode.GpuAutodrive
                ? GlobalClimateConstants.FrameStartTick(engineSimulationTick) : engineSimulationTick;
            frame.EngineCheckpoint = engineCheckpoint; frame.EngineStatus = engineStatus;
            CopyTo(groundTemperature, frame.GroundTemperature);
            CopyTo(groundHeat, frame.GroundHeat);
            CopyTo(oceanCurrentHeat, frame.OceanCurrentHeat);
            CopyTo(lowerTemperature, frame.LowerTemperature);
            CopyTo(lowerHumidity, frame.LowerHumidity);
            CopyTo(lowerSpecificHumidity, frame.LowerSpecificHumidity);
            CopyTo(lowerPressure, frame.LowerPressure);
            CopyTo(lowerMassAnomaly, frame.LowerMassAnomaly);
            CopyTo(lowerWindEast, frame.LowerWindEast);
            CopyTo(lowerWindNorth, frame.LowerWindNorth);
            CopyTo(lowerVorticity, frame.LowerVorticity);
            CopyTo(upperTemperature, frame.UpperTemperature);
            CopyTo(upperHumidity, frame.UpperHumidity);
            CopyTo(upperSpecificHumidity, frame.UpperSpecificHumidity);
            CopyTo(upperPressure, frame.UpperPressure);
            CopyTo(height500Meters, frame.Height500Meters);
            CopyTo(upperMassAnomaly, frame.UpperMassAnomaly);
            CopyTo(upperWindEast, frame.UpperWindEast);
            CopyTo(upperWindNorth, frame.UpperWindNorth);
            CopyTo(cloudCoverage, frame.CloudCoverage);
            CopyTo(cloudWater, frame.CloudWater);
            CopyTo(upperCloudWater, frame.UpperCloudWater);
            CopyTo(frontStrength, frame.FrontStrength);
            CopyTo(subgridEddyEnergy, frame.SubgridEddyEnergy);
            CopyTo(precipitation, frame.Precipitation);

            if (HasLength(seaIceCover)) CopyTo(seaIceCover, frame.SeaIceCover);
            if (HasLength(seaIceThicknessDm)) CopyTo(seaIceThicknessDm, frame.SeaIceThicknessDm);
            frame.Weather = GlobalWeatherSystems.Deserialize(weatherSystems);
            if (hasLayerData && HasLayerLengths())
            {
                frame.HasLayerData = true;
                CopyTo(layerTemperature, frame.LayerTemperature); CopyTo(layerHumidity, frame.LayerHumidity);
                CopyTo(layerPressure, frame.LayerPressure); CopyTo(layerWindEast, frame.LayerWindEast);
                CopyTo(layerWindNorth, frame.LayerWindNorth); CopyTo(layerCloudWater, frame.LayerCloudWater);
            }
            return true;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref frameTick, "frameTick", 0);
            Scribe_Values.Look(ref tileCount, "tileCount", 0);
            Scribe_Values.Look(ref engineMode, "engineMode", GlobalClimateEngineMode.Performative);
            Scribe_Values.Look(ref engineSimulationTick, "engineSimulationTick", 0);
            Scribe_Values.Look(ref engineStatus, "engineStatus");
            DataExposeUtility.LookByteArray(ref engineCheckpoint, "engineCheckpoint");
            DataExposeUtility.LookByteArray(ref groundTemperature, "groundTemperature");
            DataExposeUtility.LookByteArray(ref groundHeat, "groundHeat");
            DataExposeUtility.LookByteArray(ref oceanCurrentHeat, "oceanCurrentHeat");
            DataExposeUtility.LookByteArray(ref lowerTemperature, "lowerTemperature");
            DataExposeUtility.LookByteArray(ref lowerHumidity, "lowerHumidity");
            DataExposeUtility.LookByteArray(ref lowerSpecificHumidity, "lowerSpecificHumidity");
            LookPressureArray(ref lowerPressure, "lowerPressure", false);
            DataExposeUtility.LookByteArray(ref lowerMassAnomaly, "lowerMassAnomaly");
            DataExposeUtility.LookByteArray(ref lowerWindEast, "lowerWindEast");
            DataExposeUtility.LookByteArray(ref lowerWindNorth, "lowerWindNorth");
            DataExposeUtility.LookByteArray(ref lowerVorticity, "lowerVorticity");
            DataExposeUtility.LookByteArray(ref upperTemperature, "upperTemperature");
            DataExposeUtility.LookByteArray(ref upperHumidity, "upperHumidity");
            DataExposeUtility.LookByteArray(ref upperSpecificHumidity, "upperSpecificHumidity");
            LookPressureArray(ref upperPressure, "upperPressure", true);
            byte[] heights = Scribe.mode == LoadSaveMode.Saving && height500Meters != null
                ? DataSerializeUtility.SerializeUshort(height500Meters) : null;
            DataExposeUtility.LookByteArray(ref heights, "height500Meters");
            if (Scribe.mode == LoadSaveMode.LoadingVars && heights != null && heights.Length == tileCount * sizeof(ushort))
                height500Meters = DataSerializeUtility.DeserializeUshort(heights);
            DataExposeUtility.LookByteArray(ref upperMassAnomaly, "upperMassAnomaly");
            DataExposeUtility.LookByteArray(ref upperWindEast, "upperWindEast");
            DataExposeUtility.LookByteArray(ref upperWindNorth, "upperWindNorth");
            DataExposeUtility.LookByteArray(ref cloudCoverage, "cloudCoverage");
            DataExposeUtility.LookByteArray(ref cloudWater, "cloudWater");
            DataExposeUtility.LookByteArray(ref upperCloudWater, "upperCloudWater");
            DataExposeUtility.LookByteArray(ref frontStrength, "frontStrength");
            DataExposeUtility.LookByteArray(ref subgridEddyEnergy, "subgridEddyEnergy");
            DataExposeUtility.LookByteArray(ref precipitation, "precipitation");
            DataExposeUtility.LookByteArray(ref seaIceCover, "seaIceCover");
            DataExposeUtility.LookByteArray(ref seaIceThicknessDm, "seaIceThicknessDm");
            DataExposeUtility.LookByteArray(ref weatherSystems, "weatherSystems");
            Scribe_Values.Look(ref hasLayerData, "hasLayerData", false);
            DataExposeUtility.LookByteArray(ref layerTemperature, "layerTemperature");
            DataExposeUtility.LookByteArray(ref layerHumidity, "layerHumidity");
            LookLayerPressureArray(ref layerPressure, "layerPressure");
            DataExposeUtility.LookByteArray(ref layerWindEast, "layerWindEast");
            DataExposeUtility.LookByteArray(ref layerWindNorth, "layerWindNorth");
            DataExposeUtility.LookByteArray(ref layerCloudWater, "layerCloudWater");
            if (Scribe.mode == LoadSaveMode.LoadingVars && !HasLayerLengths()) hasLayerData = false;
        }

        private bool HasExpectedLength()
        {
            return (engineMode != GlobalClimateEngineMode.GpuAutodrive || (engineCheckpoint != null && HasLength(height500Meters)))
                && HasLength(groundTemperature)
                && HasLength(groundHeat)
                && HasLength(oceanCurrentHeat)
                && HasLength(lowerTemperature)
                && HasLength(lowerHumidity)
                && HasLength(lowerSpecificHumidity)
                && HasLength(lowerPressure)
                && HasLength(lowerMassAnomaly)
                && HasLength(lowerWindEast)
                && HasLength(lowerWindNorth)
                && HasLength(lowerVorticity)
                && HasLength(upperTemperature)
                && HasLength(upperHumidity)
                && HasLength(upperSpecificHumidity)
                && HasLength(upperPressure)
                && HasLength(upperMassAnomaly)
                && HasLength(upperWindEast)
                && HasLength(upperWindNorth)
                && HasLength(cloudCoverage)
                && HasLength(cloudWater)
                && HasLength(upperCloudWater)
                && HasLength(frontStrength)
                && HasLength(subgridEddyEnergy)
                && HasLength(precipitation);
        }

        private bool HasLength(byte[] array)
        {
            return array != null && array.Length == tileCount;
        }

        private bool HasLength(ushort[] array)
        {
            return array != null && array.Length == tileCount;
        }

        private bool HasLayerLengths()
        {
            int length = tileCount * 8;
            return layerTemperature != null && layerTemperature.Length == length
                && layerHumidity != null && layerHumidity.Length == length
                && layerPressure != null && layerPressure.Length == length
                && layerWindEast != null && layerWindEast.Length == length
                && layerWindNorth != null && layerWindNorth.Length == length
                && layerCloudWater != null && layerCloudWater.Length == length;
        }

        private static byte[] Copy(byte[] source)
        {
            if (source == null)
            {
                return null;
            }

            byte[] copy = new byte[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static ushort[] Copy(ushort[] source)
        {
            if (source == null)
            {
                return null;
            }

            ushort[] copy = new ushort[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static void CopyTo(byte[] source, byte[] target)
        {
            if (source == null || target == null)
            {
                return;
            }

            Array.Copy(source, target, Math.Min(source.Length, target.Length));
        }

        private static void CopyTo(ushort[] source, ushort[] target)
        {
            if (source == null || target == null)
            {
                return;
            }

            Array.Copy(source, target, Math.Min(source.Length, target.Length));
        }

        private void LookPressureArray(ref ushort[] values, string label, bool upperLayer)
        {
            byte[] serialized = Scribe.mode == LoadSaveMode.Saving && values != null
                ? DataSerializeUtility.SerializeUshort(values)
                : null;
            DataExposeUtility.LookByteArray(ref serialized, label);

            if (Scribe.mode != LoadSaveMode.LoadingVars || serialized == null)
            {
                return;
            }

            if (tileCount > 0 && serialized.Length == tileCount * sizeof(ushort))
            {
                values = DataSerializeUtility.DeserializeUshort(serialized);
                return;
            }

            if (tileCount > 0 && serialized.Length == tileCount)
            {
                values = new ushort[tileCount];
                for (int i = 0; i < tileCount; i++)
                {
                    float legacyPressure = GlobalQuantization.DecodeLegacyPressure(serialized[i]);
                    values[i] = upperLayer
                        ? GlobalQuantization.EncodeUpperPressure(legacyPressure)
                        : GlobalQuantization.EncodeLowerPressure(legacyPressure);
                }
            }
        }

        private void LookLayerPressureArray(ref ushort[] values, string label)
        {
            byte[] serialized = Scribe.mode == LoadSaveMode.Saving && values != null
                ? DataSerializeUtility.SerializeUshort(values) : null;
            DataExposeUtility.LookByteArray(ref serialized, label);
            if (Scribe.mode == LoadSaveMode.LoadingVars && serialized != null && serialized.Length == tileCount * 16)
                values = DataSerializeUtility.DeserializeUshort(serialized);
        }
    }
}
