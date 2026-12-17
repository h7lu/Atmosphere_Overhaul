
using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Burst
{
        public static class AtmosphereThermodynamicKernel
    {
        public struct Result
        {
            public float Temperature;
            public float Vapor;
            public float Mist;
            public float RelativeHumidity;
            public float RainGenerated;
            public float WaterEvaporated;
            public float MistEvaporated;
            public float Condensed;
            public float MistRemoved;
        }

        public static Result Advance(float temperature, float vapor, float mist,
            float velocityX, float velocityZ, float pressureSolver, float waterMask,
            bool outdoors, BurstSettings settings)
        {
            Result result = new Result();
            float currentTemp = Mathf.Max(settings.MinimumTemperatureCelsius, temperature);
            float currentVapor = Mathf.Max(0f, vapor);
            float currentMist = Mathf.Max(0f, mist);
            float latentBudget = Mathf.Max(0f, settings.MaxLatentHeatTemperatureDeltaCelsius);

            float latentPerUnit = Mathf.Max(0f, settings.LatentHeatPerUnit);

            float capacity = VaporCapacity(currentTemp, settings);
            float windSpeed = Mathf.Sqrt(velocityX * velocityX + velocityZ * velocityZ);
            float windFactor = 1f + Mathf.Max(0f, windSpeed) * Mathf.Max(0f, settings.WindEvaporationStrength);
            float absolutePressure = Mathf.Max(settings.MinimumEvaporationPressurePascals,
                PressurePascalsFromSolver(pressureSolver, settings));
            float pressureFactor = Mathf.Clamp(
                settings.StandardPressure / absolutePressure,
                1f, Mathf.Max(1f, settings.MaxPressureEvaporationFactor));
            float waterEvaporated = Mathf.Max(0f, capacity - currentVapor)
                * settings.EvaporationRate * windFactor * pressureFactor
                * Mathf.Max(0f, waterMask) * settings.TimeStep;
            waterEvaporated = LimitByLatentBudget(waterEvaporated, latentBudget, latentPerUnit);
            currentVapor += waterEvaporated;
            currentTemp = ApplyLatent(currentTemp,
                -waterEvaporated * settings.LatentHeatPerUnit, ref latentBudget, settings);

            capacity = VaporCapacity(currentTemp, settings);
            float evaporationThreshold = capacity * Mathf.Clamp01(settings.MistEvaporationHumidityRatio);
            float mistEvaporated = Mathf.Min(Mathf.Max(0f, evaporationThreshold - currentVapor)
                * settings.MistEvaporationRate * settings.TimeStep, currentMist);
            mistEvaporated = LimitByLatentBudget(mistEvaporated, latentBudget, latentPerUnit);
            if (mistEvaporated < Mathf.Max(0f, settings.MistMinimumPhaseChange)) mistEvaporated = 0f;
            currentMist -= mistEvaporated;
            currentVapor += mistEvaporated;
            currentTemp = ApplyLatent(currentTemp,
                -mistEvaporated * settings.LatentHeatPerUnit, ref latentBudget, settings);

            capacity = VaporCapacity(currentTemp, settings);
            float condensationThreshold = capacity * Mathf.Max(1f, settings.MistCondensationSupersaturationRatio);
            float excessVapor = Mathf.Max(0f, currentVapor - condensationThreshold);
            float condensed = Mathf.Min(excessVapor
                * settings.CondensationRate * settings.TimeStep, excessVapor);
            condensed = LimitByLatentBudget(condensed, latentBudget, latentPerUnit);
            if (condensed < Mathf.Max(0f, settings.MistMinimumPhaseChange)) condensed = 0f;
            currentVapor -= condensed;
            currentMist += condensed;
            currentTemp = ApplyLatent(currentTemp,
                condensed * settings.LatentHeatPerUnit, ref latentBudget, settings);

            float rain = Mathf.Max(0f, currentMist - settings.MaxMistDensity);
            currentMist -= rain;
            float beforeOutdoorDissipation = currentMist;
            if (outdoors && settings.OutdoorMistDissipation > 0f)
                currentMist = Mathf.Max(0f, currentMist *
                    (1f - settings.OutdoorMistDissipation * settings.TimeStep));
            float mistRemoved = beforeOutdoorDissipation - currentMist;
            float floor = Mathf.Max(0f, settings.MistNumericalFloor);
            if (currentMist > 0f && currentMist < floor)
            {
                rain += currentMist;
                currentMist = 0f;
            }

            result.Temperature = currentTemp;
            result.Vapor = currentVapor;
            result.Mist = currentMist;
            result.RelativeHumidity = Mathf.Clamp01(currentVapor / VaporCapacity(currentTemp, settings));
            result.RainGenerated = rain;
            result.WaterEvaporated = waterEvaporated;
            result.MistEvaporated = mistEvaporated;
            result.Condensed = condensed;
            result.MistRemoved = mistRemoved + rain;
            return result;
        }

        public static float VaporCapacity(float temperatureCelsius, BurstSettings settings)
        {
            BurstSettings s = settings;
            float clamped = Mathf.Max(settings.DefaultMinimumTemperature,
                temperatureCelsius);
            clamped = Mathf.Min(clamped, Mathf.Max(-50f, s.MaxHumidityModelTemperatureCelsius));
            float denominator = Mathf.Max(1f, s.MagnusTetensDenominatorOffset + clamped);
            return Mathf.Max(s.MinimumVaporCapacity,
                s.VaporCapacityBase * Mathf.Exp((s.MagnusTetensNumerator * clamped) / denominator));
        }

                private static float LimitByLatentBudget(float amount, float remainingBudget, float latentPerUnit)
        {
            if (amount <= 0f || latentPerUnit <= 0f) return amount;
            return Mathf.Min(amount, Mathf.Max(0f, remainingBudget) / latentPerUnit);
        }

        private static float PressurePascalsFromSolver(float pressure, BurstSettings settings)
        {
            float value = settings.StandardPressure + pressure * settings.PressureScale;
            return value < 0f ? 0f : value;
        }

        private static float ApplyLatent(float temperature, float requestedDelta,
            ref float remainingBudget, BurstSettings settings)
        {
            if (requestedDelta == 0f || remainingBudget <= 0f) return temperature;
            float magnitude = Mathf.Min(Mathf.Abs(requestedDelta), remainingBudget);
            remainingBudget -= magnitude;
            return Mathf.Max(settings.MinimumTemperatureCelsius,
                temperature + Mathf.Sign(requestedDelta) * magnitude);
        }
    }
}
