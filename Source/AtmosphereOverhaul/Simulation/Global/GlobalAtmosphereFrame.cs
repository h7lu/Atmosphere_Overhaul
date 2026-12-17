namespace AtmosphereOverhaul.Simulation.Global
{
    public sealed class GlobalAtmosphereFrame
    {
        public int FrameTick { get; private set; }
        public int FrameIndex { get; private set; }
        public readonly int TileCount;
        public GlobalClimateEngineMode EngineMode;
        public int EngineSimulationTick;

        public byte[] EngineCheckpoint;
        public string EngineStatus;

        public GlobalWeatherSystems Weather;

        public float MeanCourantNumber { get; private set; }
        public float MeanTransportedFraction { get; private set; }
        public float MeanScalarTransportTendency { get; private set; }
        public float MeanScalarSourceTendency { get; private set; }
        public float MeanDiffusionTendency { get; private set; }

        public readonly byte[] GroundTemperature;
        public readonly byte[] GroundHeat;
        public readonly byte[] OceanCurrentHeat;

        public readonly byte[] LowerTemperature;
        public readonly byte[] LowerHumidity;
        public readonly byte[] LowerSpecificHumidity;
        public readonly ushort[] LowerPressure;
        public readonly byte[] LowerMassAnomaly;
        public readonly byte[] LowerWindEast;
        public readonly byte[] LowerWindNorth;
        public readonly byte[] LowerVorticity;

        public readonly byte[] UpperTemperature;
        public readonly byte[] UpperHumidity;
        public readonly byte[] UpperSpecificHumidity;
        public readonly ushort[] UpperPressure;
        public readonly ushort[] Height500Meters;
        public readonly byte[] UpperMassAnomaly;
        public readonly byte[] UpperWindEast;
        public readonly byte[] UpperWindNorth;

        public readonly byte[] CloudCoverage;
        public readonly byte[] CloudWater;
        public readonly byte[] UpperCloudWater;
        public readonly byte[] FrontStrength;
        public readonly byte[] SubgridEddyEnergy;
        public readonly byte[] Precipitation;

        public readonly byte[] SeaIceCover;
        public readonly byte[] SeaIceThicknessDm;
        public bool HasLayerData;
        public readonly byte[] LayerTemperature;
        public readonly byte[] LayerHumidity;
        public readonly ushort[] LayerPressure;
        public readonly byte[] LayerWindEast;
        public readonly byte[] LayerWindNorth;
        public readonly byte[] LayerCloudWater;

        public GlobalAtmosphereFrame(int frameTick, int tileCount)
        {
            ResetFrameTick(frameTick);
            TileCount = tileCount;

            GroundTemperature = new byte[tileCount];
            GroundHeat = new byte[tileCount];
            OceanCurrentHeat = new byte[tileCount];

            LowerTemperature = new byte[tileCount];
            LowerHumidity = new byte[tileCount];
            LowerSpecificHumidity = new byte[tileCount];
            LowerPressure = new ushort[tileCount];
            LowerMassAnomaly = new byte[tileCount];
            LowerWindEast = new byte[tileCount];
            LowerWindNorth = new byte[tileCount];
            LowerVorticity = new byte[tileCount];

            UpperTemperature = new byte[tileCount];
            UpperHumidity = new byte[tileCount];
            UpperSpecificHumidity = new byte[tileCount];
            UpperPressure = new ushort[tileCount];
            Height500Meters = new ushort[tileCount];
            UpperMassAnomaly = new byte[tileCount];
            UpperWindEast = new byte[tileCount];
            UpperWindNorth = new byte[tileCount];

            CloudCoverage = new byte[tileCount];
            CloudWater = new byte[tileCount];
            UpperCloudWater = new byte[tileCount];
            FrontStrength = new byte[tileCount];
            SubgridEddyEnergy = new byte[tileCount];
            Precipitation = new byte[tileCount];
            SeaIceCover = new byte[tileCount];
            SeaIceThicknessDm = new byte[tileCount];
            int layerValues = 8 * tileCount;
            LayerTemperature = new byte[layerValues]; LayerHumidity = new byte[layerValues];
            LayerPressure = new ushort[layerValues]; LayerWindEast = new byte[layerValues];
            LayerWindNorth = new byte[layerValues]; LayerCloudWater = new byte[layerValues];
        }

        public void RelabelFrameTick(int frameTick)
        {
            FrameTick = GlobalClimateConstants.FrameStartTick(frameTick);
            FrameIndex = GlobalClimateConstants.FrameIndexForTick(FrameTick);
            EngineSimulationTick = FrameTick;
        }

        public void ResetFrameTick(int frameTick)
        {
            FrameTick = GlobalClimateConstants.FrameStartTick(frameTick);
            FrameIndex = GlobalClimateConstants.FrameIndexForTick(FrameTick);
            EngineMode = GlobalClimateEngineMode.Performative;
            EngineSimulationTick = FrameTick;
            EngineCheckpoint = null;
            EngineStatus = null;
            Weather = null;
            SetTransportDiagnostics(0f, 0f, 0f, 0f, 0f);
        }

        public void SetTransportDiagnostics(
            float meanCourantNumber,
            float meanTransportedFraction,
            float meanScalarTransportTendency,
            float meanScalarSourceTendency,
            float meanDiffusionTendency)
        {
            MeanCourantNumber = meanCourantNumber;
            MeanTransportedFraction = meanTransportedFraction;
            MeanScalarTransportTendency = meanScalarTransportTendency;
            MeanScalarSourceTendency = meanScalarSourceTendency;
            MeanDiffusionTendency = meanDiffusionTendency;
        }

        public bool IsValidTile(int tileId)
        {
            return (uint)tileId < (uint)TileCount;
        }

        public void CopyValuesFrom(GlobalAtmosphereFrame source)
        {
            if (source == null || source.TileCount != TileCount)
            {
                return;
            }

            System.Array.Copy(source.GroundTemperature, GroundTemperature, TileCount);
            EngineMode = source.EngineMode;
            EngineSimulationTick = source.EngineSimulationTick;
            EngineCheckpoint = source.EngineCheckpoint;
            EngineStatus = source.EngineStatus;
            Weather = source.Weather;
            System.Array.Copy(source.GroundHeat, GroundHeat, TileCount);
            System.Array.Copy(source.OceanCurrentHeat, OceanCurrentHeat, TileCount);
            System.Array.Copy(source.LowerTemperature, LowerTemperature, TileCount);
            System.Array.Copy(source.LowerHumidity, LowerHumidity, TileCount);
            System.Array.Copy(source.LowerSpecificHumidity, LowerSpecificHumidity, TileCount);
            System.Array.Copy(source.LowerPressure, LowerPressure, TileCount);
            System.Array.Copy(source.LowerMassAnomaly, LowerMassAnomaly, TileCount);
            System.Array.Copy(source.LowerWindEast, LowerWindEast, TileCount);
            System.Array.Copy(source.LowerWindNorth, LowerWindNorth, TileCount);
            System.Array.Copy(source.LowerVorticity, LowerVorticity, TileCount);
            System.Array.Copy(source.UpperTemperature, UpperTemperature, TileCount);
            System.Array.Copy(source.UpperHumidity, UpperHumidity, TileCount);
            System.Array.Copy(source.UpperSpecificHumidity, UpperSpecificHumidity, TileCount);
            System.Array.Copy(source.UpperPressure, UpperPressure, TileCount);
            System.Array.Copy(source.Height500Meters, Height500Meters, TileCount);
            System.Array.Copy(source.UpperMassAnomaly, UpperMassAnomaly, TileCount);
            System.Array.Copy(source.UpperWindEast, UpperWindEast, TileCount);
            System.Array.Copy(source.UpperWindNorth, UpperWindNorth, TileCount);
            System.Array.Copy(source.CloudCoverage, CloudCoverage, TileCount);
            System.Array.Copy(source.CloudWater, CloudWater, TileCount);
            System.Array.Copy(source.UpperCloudWater, UpperCloudWater, TileCount);
            System.Array.Copy(source.FrontStrength, FrontStrength, TileCount);
            System.Array.Copy(source.SubgridEddyEnergy, SubgridEddyEnergy, TileCount);
            System.Array.Copy(source.Precipitation, Precipitation, TileCount);
            System.Array.Copy(source.SeaIceCover, SeaIceCover, TileCount);
            System.Array.Copy(source.SeaIceThicknessDm, SeaIceThicknessDm, TileCount);
            HasLayerData = source.HasLayerData;
            System.Array.Copy(source.LayerTemperature, LayerTemperature, LayerTemperature.Length);
            System.Array.Copy(source.LayerHumidity, LayerHumidity, LayerHumidity.Length);
            System.Array.Copy(source.LayerPressure, LayerPressure, LayerPressure.Length);
            System.Array.Copy(source.LayerWindEast, LayerWindEast, LayerWindEast.Length);
            System.Array.Copy(source.LayerWindNorth, LayerWindNorth, LayerWindNorth.Length);
            System.Array.Copy(source.LayerCloudWater, LayerCloudWater, LayerCloudWater.Length);
            SetTransportDiagnostics(
                source.MeanCourantNumber,
                source.MeanTransportedFraction,
                source.MeanScalarTransportTendency,
                source.MeanScalarSourceTendency,
                source.MeanDiffusionTendency);
        }

        public GlobalAtmosphereSample Sample(int tileId)
        {
            GlobalAtmosphereSample sample = default(GlobalAtmosphereSample);
            if (!IsValidTile(tileId))
            {
                return sample;
            }

            sample.GroundTemperatureCelsius = GlobalQuantization.DecodeLowerTemperature(GroundTemperature[tileId]);
            sample.IsGpuAutodrive = EngineMode == GlobalClimateEngineMode.GpuAutodrive;
            sample.Height500Meters = Height500Meters[tileId];
            sample.LowerCloudWaterMillimeters = GlobalQuantization.DecodeCloudWaterMillimeters(CloudWater[tileId]);
            sample.GroundHeatCelsius = GlobalQuantization.DecodeGroundHeat(GroundHeat[tileId]);
            sample.OceanCurrentHeatCelsius = GlobalQuantization.DecodeOceanHeat(OceanCurrentHeat[tileId]);

            sample.LowerTemperatureCelsius = GlobalQuantization.DecodeLowerTemperature(LowerTemperature[tileId]);
            sample.LowerHumidity01 = GlobalQuantization.DecodeHumidity01(LowerHumidity[tileId]);
            sample.LowerPressureSolver = GlobalQuantization.DecodeLowerPressure(LowerPressure[tileId]);
            sample.LowerWindEast = GlobalQuantization.DecodeWind(LowerWindEast[tileId]);
            sample.LowerWindNorth = GlobalQuantization.DecodeWind(LowerWindNorth[tileId]);
            sample.LowerVorticity = GlobalQuantization.DecodeVorticity(LowerVorticity[tileId]);

            sample.UpperTemperatureCelsius = GlobalQuantization.DecodeUpperTemperature(UpperTemperature[tileId]);
            sample.UpperHumidity01 = GlobalQuantization.DecodeHumidity01(UpperHumidity[tileId]);
            sample.UpperSpecificHumidity = GlobalQuantization.DecodeSpecificHumidity(UpperSpecificHumidity[tileId]);
            sample.UpperPressureSolver = GlobalQuantization.DecodeUpperPressure(UpperPressure[tileId]);
            sample.UpperWindEast = GlobalQuantization.DecodeWind(UpperWindEast[tileId]);
            sample.UpperWindNorth = GlobalQuantization.DecodeWind(UpperWindNorth[tileId]);

            sample.CloudCoverage01 = GlobalQuantization.DecodeCloud01(CloudCoverage[tileId]);
            sample.UpperCloudWaterMillimeters = GlobalQuantization.DecodeCloudWaterMillimeters(UpperCloudWater[tileId]);
            sample.SubgridEddyEnergy01 = GlobalQuantization.DecodeCloud01(SubgridEddyEnergy[tileId]);
            sample.PrecipitationChance01 = GlobalQuantization.DecodeCloud01(Precipitation[tileId]);
            return sample;
        }
    }
}
