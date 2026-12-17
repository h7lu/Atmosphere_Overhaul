using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global
{
    public static class GlobalQuantization
    {
        public const byte ByteMin = 0;

        public const byte ByteMax = 255;
        public const ushort UShortMin = 0;
        public const ushort UShortMax = ushort.MaxValue;

        private const float LowerTemperatureMin = -80f;
        private const float LowerTemperatureMax = 70f;
        private const float UpperTemperatureMin = -100f;
        private const float UpperTemperatureMax = 40f;
        private const float LayerTemperatureMin = -100f;
        private const float LayerTemperatureMax = 70f;
        private const float LayerPressureMin = 5000f;
        private const float LayerPressureMax = 105000f;
        private const float LegacyPressureSolverMin = -128f;
        private const float LegacyPressureSolverMax = 128f;
        private const float LowerPressureSolverMin = -64f;
        private const float LowerPressureSolverMax = 64f;
        private const float UpperPressureSolverMin = -48f;
        private const float UpperPressureSolverMax = 48f;
        private const float LayerMassAnomalyMin = -64f;
        private const float LayerMassAnomalyMax = 64f;
        private const float WindMin = -90f;
        private const float WindMax = 120f;
        private const float VorticityMin = -24f;
        private const float VorticityMax = 24f;

        private const float GroundHeatMin = -80f;
        private const float GroundHeatMax = 80f;
        private const float OceanHeatMin = -40f;
        private const float OceanHeatMax = 40f;
        private const float SpecificHumidityMax = 0.030f;
        private const float CloudWaterColumnMaxMillimeters = 24f;

        public static byte EncodeByte(float value, float min, float max)
        {
            if (max <= min)
            {
                return ByteMin;
            }

            float normalized = Mathf.InverseLerp(min, max, value);
            return (byte)Mathf.Clamp(Mathf.RoundToInt(normalized * ByteMax), ByteMin, ByteMax);
        }

        public static float DecodeByte(byte encoded, float min, float max)
        {
            return Mathf.Lerp(min, max, encoded / 255f);
        }

        public static ushort EncodeUShort(float value, float min, float max)
        {
            if (max <= min)
            {
                return UShortMin;
            }

            float normalized = Mathf.InverseLerp(min, max, value);
            return (ushort)Mathf.Clamp(Mathf.RoundToInt(normalized * UShortMax), UShortMin, UShortMax);
        }

        public static float DecodeUShort(ushort encoded, float min, float max)
        {
            return Mathf.Lerp(min, max, encoded / (float)UShortMax);
        }

        public static byte EncodeLowerTemperature(float celsius)
        {
            return EncodeByte(celsius, LowerTemperatureMin, LowerTemperatureMax);
        }

        public static float DecodeLowerTemperature(byte encoded)
        {
            return DecodeByte(encoded, LowerTemperatureMin, LowerTemperatureMax);
        }

        public static byte EncodeUpperTemperature(float celsius)
        {
            return EncodeByte(celsius, UpperTemperatureMin, UpperTemperatureMax);
        }

        public static float DecodeUpperTemperature(byte encoded)
        {
            return DecodeByte(encoded, UpperTemperatureMin, UpperTemperatureMax);
        }

        public static byte EncodeLayerTemperature(float celsius) => EncodeByte(celsius, LayerTemperatureMin, LayerTemperatureMax);
        public static float DecodeLayerTemperature(byte encoded) => DecodeByte(encoded, LayerTemperatureMin, LayerTemperatureMax);
        public static ushort EncodeLayerPressure(float pascals) => EncodeUShort(pascals, LayerPressureMin, LayerPressureMax);
        public static float DecodeLayerPressure(ushort encoded) => DecodeUShort(encoded, LayerPressureMin, LayerPressureMax);

        public static byte EncodeHumidity01(float humidity)
        {
            return EncodeByte(Mathf.Clamp01(humidity), 0f, 1f);
        }

        public static float DecodeHumidity01(byte encoded)
        {
            return encoded / 255f;
        }

        public static byte EncodeSpecificHumidity(float kilogramsPerKilogram)
        {
            float normalized = Mathf.Clamp01(kilogramsPerKilogram / SpecificHumidityMax);
            return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(normalized) * ByteMax), ByteMin, ByteMax);
        }

        public static float DecodeSpecificHumidity(byte encoded)
        {
            float normalized = encoded / 255f;
            return normalized * normalized * SpecificHumidityMax;
        }

        public static ushort EncodeLowerPressure(float pressure)
        {
            return EncodeUShort(pressure, LowerPressureSolverMin, LowerPressureSolverMax);
        }

        public static float DecodeLowerPressure(ushort encoded)
        {
            return DecodeUShort(encoded, LowerPressureSolverMin, LowerPressureSolverMax);
        }

        public static ushort EncodeUpperPressure(float pressure)
        {
            return EncodeUShort(pressure, UpperPressureSolverMin, UpperPressureSolverMax);
        }

        public static float DecodeUpperPressure(ushort encoded)
        {
            return DecodeUShort(encoded, UpperPressureSolverMin, UpperPressureSolverMax);
        }

        public static float DecodeLegacyPressure(byte encoded)
        {
            return DecodeByte(encoded, LegacyPressureSolverMin, LegacyPressureSolverMax);
        }

        public static byte EncodeLayerMassAnomaly(float anomaly)
        {
            return EncodeByte(anomaly, LayerMassAnomalyMin, LayerMassAnomalyMax);
        }

        public static byte EncodeWind(float metersPerSecond)
        {
            return EncodeByte(metersPerSecond, WindMin, WindMax);
        }

        public static float DecodeWind(byte encoded)
        {
            return DecodeByte(encoded, WindMin, WindMax);
        }

        public static byte EncodeVorticity(float vorticity)
        {
            return EncodeByte(vorticity, VorticityMin, VorticityMax);
        }

        public static float DecodeVorticity(byte encoded)
        {
            return DecodeByte(encoded, VorticityMin, VorticityMax);
        }

        public static byte EncodeGroundHeat(float celsiusDelta)
        {
            return EncodeByte(celsiusDelta, GroundHeatMin, GroundHeatMax);
        }

        public static float DecodeGroundHeat(byte encoded)
        {
            return DecodeByte(encoded, GroundHeatMin, GroundHeatMax);
        }

        public static byte EncodeOceanHeat(float celsiusDelta)
        {
            return EncodeByte(celsiusDelta, OceanHeatMin, OceanHeatMax);
        }

        public static float DecodeOceanHeat(byte encoded)
        {
            return DecodeByte(encoded, OceanHeatMin, OceanHeatMax);
        }

        public static byte EncodeCloud01(float coverage)
        {
            return EncodeByte(Mathf.Clamp01(coverage), 0f, 1f);
        }

        public static float DecodeCloud01(byte encoded)
        {
            return encoded / 255f;
        }

        public static byte EncodeCloudWaterMillimeters(float millimeters)
        {
            float normalized = Mathf.Clamp01(millimeters / CloudWaterColumnMaxMillimeters);
            return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(normalized) * ByteMax), ByteMin, ByteMax);
        }

        public static float DecodeCloudWaterMillimeters(byte encoded)
        {
            float normalized = encoded / 255f;
            return normalized * normalized * CloudWaterColumnMaxMillimeters;
        }
    }
}
