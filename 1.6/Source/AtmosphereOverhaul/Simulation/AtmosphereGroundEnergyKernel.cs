using UnityEngine;

namespace AtmosphereOverhaul.Simulation
{
        public static class AtmosphereGroundEnergyKernel
    {
        public struct Result
        {
            public float GroundTemperature;
            public float AirTemperatureDelta;
            public float MoistureDelta;
        }

        private const float TicksPerTimeStep = 30f;

        private const float DeepRoofTargetCelsius = 15f;
        private const float DeepRoofEqualizePerTick = 5e-5f;

        public static Result Advance(float groundTemperature, float airTemperature,
            bool roofed, float groundAlbedo, float groundThermalRate,
            float groundMinimum, float groundMaximum, float roofAlbedo,
            float roofThermalRate, float canopyShade, float transpirationRate,
            LocalAtmosphereSettings settings, float sunPower)
        {
            float dt = settings.TimeStep;
            float shade = Mathf.Clamp01(canopyShade);
            float cellSun = roofed ? 0f : sunPower * (1f - shade);
            float ground = groundTemperature;
            bool fixedGround = groundMinimum == groundMaximum;
            if (fixedGround) ground = groundMinimum;
            else if (!roofed)
            {
                float net = cellSun * (1f - groundAlbedo)
                    - settings.GroundRadiativeRate *
                        (ground - settings.GroundSkyRadiativeTemperatureCelsius)
                    - settings.GroundOutdoorCouplingRate *
                        (ground - settings.AmbientTemperatureCelsius);
                float change = net * groundThermalRate * dt;

                float anchor = settings.GroundSkinAnchor;
                if (anchor > 0f && settings.GroundSkinExcessValid > 0.5f)
                {
                    float excess = settings.GroundSkinExcessCelsius;
                    float sunShare = 1f;
                    if (sunPower > 0.02f)
                        sunShare = Mathf.Clamp(cellSun * (1f - groundAlbedo) / (sunPower * (1f - settings.GroundAnchorReferenceAlbedo)), 0f, 1.5f);
                    float target = settings.AmbientTemperatureCelsius + (excess > 0f ? excess * sunShare : excess);
                    float pull = (target - ground) * Mathf.Min(1f, settings.GroundSkinAnchorRate * groundThermalRate * dt);
                    change = change + (pull - change) * Mathf.Min(1f, anchor);
                }
                ground = Mathf.Clamp(ground + change, groundMinimum, groundMaximum);
            }

            float temperatureDelta;
            if (roofed && !fixedGround)
            {
                float exchange = Mathf.Min(0.5f, settings.RoofedFloorExchangePerTick * TicksPerTimeStep * dt);
                float flux = (ground - airTemperature) * exchange;
                temperatureDelta = flux;
                ground = Mathf.Clamp(ground - flux / Mathf.Max(1f, settings.FloorHeatCapacityRatio), groundMinimum, groundMaximum);

                if (roofThermalRate > 0f && settings.SubsurfaceSoilAnchorValid > 0.5f && settings.RoofedFloorSoilAnchorPerTick > 0f)
                {
                    float soilPull = Mathf.Min(0.5f, settings.RoofedFloorSoilAnchorPerTick * TicksPerTimeStep * dt);
                    ground = Mathf.Clamp(ground + (settings.SubsurfaceSoilTemperatureCelsius - ground) * soilPull, groundMinimum, groundMaximum);
                }
            }
            else
                temperatureDelta = (ground - airTemperature) * settings.GroundAirConductionRate * dt;
            if (roofed)
            {
                float absorbed = cellSun * (1f - roofAlbedo) * settings.RoofAirHeatingRate;
                float loss = (airTemperature - settings.AmbientTemperatureCelsius)
                    * settings.RoofAirCouplingRate;
                temperatureDelta += (absorbed - loss) * roofThermalRate * dt;

                if (roofThermalRate <= 0f && airTemperature > DeepRoofTargetCelsius)
                    temperatureDelta += (DeepRoofTargetCelsius - airTemperature)
                        * Mathf.Min(0.5f, DeepRoofEqualizePerTick * TicksPerTimeStep * dt);
            }

            float activity = settings.MaxSolarPower > 0f
                ? Mathf.Clamp01(sunPower / settings.MaxSolarPower) : 0f;
            float moistureDelta = Mathf.Max(0f, transpirationRate) * activity * dt;
            temperatureDelta -= moistureDelta * settings.LatentHeatPerUnit;
            return new Result
            {
                GroundTemperature = ground,
                AirTemperatureDelta = temperatureDelta,
                MoistureDelta = moistureDelta
            };
        }
    }
}
