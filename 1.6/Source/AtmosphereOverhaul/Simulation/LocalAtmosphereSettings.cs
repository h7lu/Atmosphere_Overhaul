namespace AtmosphereOverhaul.Simulation
{
    public sealed class LocalAtmosphereSettings
    {
        public const int DefaultSimulationIntervalTicks = 30;
        public const float DefaultMaxWindSpeedMetersPerSecond = 120f;
        public const float DefaultMaxMistDensity = 100f;
        public const float DefaultOutdoorMistDissipation = 0.25f;
        public const float DefaultMaxHumidityModelTemperatureCelsius = 200f;
        public const float DefaultMaxLatentHeatTemperatureDeltaCelsius = 4f;
        public const float DefaultGasDiffusion = 0.4f;
        public const int DefaultGasDiffusionIterations = 1;
        public const int DefaultOxygenPercent = 21;
        public const float DefaultOutdoorOxygenRelaxation = 0f;
        public const float DefaultAmbientWindNudgeFraction = 0.05f;
        public const float DefaultMistEvaporationRate = 0.2f;
        public const float DefaultWindEvaporationStrength = 0.05f;
        public const float DefaultMinimumEvaporationPressurePascals = 20000f;
        public const float DefaultMaxPressureEvaporationFactor = 2.5f;
        public const int DefaultOpenBoundaryBandWidth = 8;
        public const float DefaultBoundaryPressureRelaxation = 0.45f;
        public const float DefaultBoundaryVelocityRelaxation = 0.18f;
        public const float DefaultMinimumTemperatureCelsius = -273f;
        public const float DefaultMinimumVaporCapacity = 0.001f;
        public const float DefaultMagnusTetensNumerator = 17.6f;
        public const float DefaultMagnusTetensDenominatorOffset = 243.0f;
        public const float DefaultNonRainAmbientHumidityScale = 0.75f;
        public const float DefaultOutdoorTemperatureRelaxation = 0.15f;
        public const float DefaultThermalPressureTemperatureThreshold = 0.1f;
        public const int DefaultMistPawnEffectIntervalTicks = 60;
        public const float DefaultDenseMistThoughtThresholdRatio = 0.35f;
        public const float DefaultMistVisibilityThresholdRatio = 0.2f;
        public const float DefaultMinimumMistVisibilityFactor = 0.7f;
        public const float DefaultMistCondensationSupersaturationRatio = 1.03f;
        public const float DefaultMistEvaporationHumidityRatio = 0.98f;
        public const float DefaultMistMinimumPhaseChange = 0.005f;
        public const float DefaultMistNumericalFloor = 0.05f;
        public const float DefaultMistRenderZeroDensity = 1f;
        public const float DefaultMistRenderFullDensity = 3f;
        public const float DefaultMistGameplayReleaseRatio = 0.75f;
        public const float DefaultBlindSmokeDissipationPerTick = 0.02f;
        public const float DefaultToxGasDissipationPerTick = 0.01f;
        public const float DefaultRotStinkDissipationPerTick = 0.02f;
        public const float DefaultDeadlifeDustDissipationPerTick = 0.01f;
        public const float DefaultVacuumGasDissipationPerTickFactor = 25f;
        public const float DefaultRainHumidityThreshold = 0.01f;
        public const float DefaultHeatEqualizationMultiplier = 1.25f;

        public const float DefaultWindDamageEnabled = 1f;
        public const int DefaultWindDamageCheckIntervalTicks = 30;
        public const float DefaultWindDamageBaseSpeed = 2.24f;
        public const float DefaultWindDamageSpeedPerHitPoint = 0.056f;
        public const float DefaultWindDamageRatePerHour = 0.75f;
        public const float DefaultWindDamageChunkMin = 0.2f;
        public const float DefaultWindDamageChunkMax = 0.5f;
        public const float DefaultWindDamageGlancingFactor = 0.4f;
        public const float DefaultWindDamageGustFactor = 1f;
        public const float DefaultWindDamageShareBeta = 0.8f;
        public const float DefaultWindDamageCapacityExponent = 1.7f;
        public const float DefaultWindDamageMinCapacity = 0.25f;
        public const float DefaultWindDamageDoorShare = 0.5f;
        public const int DefaultWindDamageStormStartSweeps = 12;
        public const int DefaultWindDamageMaxEventsPerCheck = 64;
        public const float DefaultWindDamageRefundFraction = 0.25f;

        public const float DefaultWindDamagePassablesEnabled = 1f;
        public const float DefaultWindDamagePassableBaseSpeed = 2f;
        public const float DefaultWindDamagePassableSpeedPerHitPoint = 0.05f;
        public const float DefaultWindDamageMinFillPercent = 0.1f;
        public const float DefaultWindDamageGustLoad = 2.5f;
        public const float DefaultWindDamageOpenDoorFill = 0.3f;
        public const float DefaultWindDamageDragCoefficient = 1.2f;
        public const float DefaultWindDamageFriction = 0.6f;
        public const float DefaultWindDamageAnchorLight = 1f;
        public const float DefaultWindDamageAnchorMedium = 2f;
        public const float DefaultWindDamageAnchorHeavy = 4f;
        public const float DefaultWindDamageTumbleDamageMin = 0.05f;
        public const float DefaultWindDamageTumbleDamageMax = 0.15f;
        public const float DefaultWindDamageSalvageChance = 0.5f;
        public const float DefaultWindDamageSalvageHitPointFraction = 0.1f;
        public const float DefaultWindDamageUprootChance = 0.3f;
        public const float DefaultWindDamageUprootRainMultiplier = 2f;
        public const float DefaultWindDamageFallenTimberFraction = 0.25f;
        public const float DefaultWindDamageCarryCellsPerSpeed = 0.05f;
        public const float DefaultWindDamagePlantListStormSpeed = 8f;
        public const float DefaultWindDamagePlantExposureFactor = 2f;
        public const float DefaultWindDamageWildPlantExposure = 0.1f;
        public const int DefaultWindDamageMaxWildEventsPerCheck = 256;

        public const float DefaultWindDamageRoofsEnabled = 1f;
        public const float DefaultWindDamageRoofRatingSpeed = 91.3f;
        public const float DefaultWindDamageRoofUnderCoefficient = 1.2f;
        public const float DefaultWindDamageRoofEdgeCoefficient = 1.8f;
        public const float DefaultWindDamageRoofMinSupport = 0.4f;
        public const float DefaultWindDamageRoofDeadLoadPa = 1000f;
        public const float DefaultWindDamageRoofRatePerHour = 6f;
        public const float DefaultWindDamageRoofPressureScale = 0.2f;
        public const int DefaultWindDamageMaxRoofEventsPerCheck = 64;
        public const float DefaultWindDamageRoofDebrisCarryCells = 3f;
        public const int DefaultWindDamageRoofEffectTicks = 90;
        public const int DefaultWindDamageMaxRoofEffectsPerCheck = 24;
        public const float DefaultWindDamageRoofCornerCoefficient = 2.8f;
        public const float DefaultWindDamageRoofGustFactor = 1.4f;

        public const float DefaultPlantSwayEnabled = 1f;
        public const int DefaultPlantSwayUpdateIntervalTicks = 60;
        public const float DefaultPlantSwayDirtyStepSeconds = 0.15f;
        public const int DefaultPlantSwaySectionsPerStep = 1;
        public const float DefaultPlantSwayReferenceSpeed = 8f;
        public const float DefaultPlantSwayLevel1Speed = 2f;
        public const float DefaultPlantSwayLevel2Speed = 5f;
        public const float DefaultPlantSwayLevel3Speed = 10f;
        public const float DefaultPlantSwayHysteresis = 0.2f;
        public const int DefaultPlantSwayMinHoldTicks = 600;
        public const float DefaultPlantSwayAmplitudeCalm = 1f;
        public const float DefaultPlantSwayAmplitudeBreeze = 2f;
        public const float DefaultPlantSwayAmplitudeStrong = 3.5f;
        public const float DefaultPlantSwayAmplitudeStorm = 5f;
        public const float DefaultPlantSwayLeanBreeze = 0.03f;
        public const float DefaultPlantSwayLeanStrong = 0.07f;
        public const float DefaultPlantSwayLeanStorm = 0.12f;
        public const float DefaultPlantSwayLeanZShare = 0.5f;
        public const float DefaultPlantSwayPhaseFloor = 0.5f;
        public const float DefaultPlantSwayShaderEnabled = 1f;
        public const float DefaultPlantSwayShaderLeanScale = 12f;
        public const float DefaultPlantSwayShaderGustCells = 0.5f;
        public const float DefaultPlantSwayShaderGustFrequency = 0.6f;
        public const float DefaultPlantSwayPhaseStorm = 1.5f;
        public const float DefaultPlantSwayShaderAlign = 0.75f;
        public const float DefaultPlantSwayShaderGustSpeed = 1f;
        public const float DefaultPlantSwayShaderWindCells = 2f;
        public const float DefaultPlantSwayExtremeSpeed = 80f;
        public const float DefaultPlantSwayLeanExtreme = 0.68f;
        public const float DefaultPlantSwayShaderGustExtreme = 1f;
        public const float DefaultPlantSwayResponseTicks = 120f;
        public const float DefaultWindTransportPawnStaggerSpeed = 20f;
        public const float DefaultWindTransportPawnKnockdownSpeed = 28f;
        public const float DefaultWindTransportPawnThrowSpeed = 40f;
        public const float DefaultWindTransportPawnMaxDistance = 6f;
        public const float DefaultWindTransportPawnJoulesPerHp = 150f;
        public const float DefaultWindTransportMaxThrowsPerCheck = 4f;
        public const float DefaultWindTransportStaggerTicks = 60f;
        public const float DefaultWindTransportStunMinTicks = 60f;
        public const float DefaultWindTransportStunMaxTicks = 180f;
        public const float DefaultWindTransportLieMinTicks = 180f;
        public const float DefaultWindTransportLieMaxTicks = 480f;
        public const float DefaultWindTransportReturnMinHours = 2f;
        public const float DefaultWindTransportReturnMaxHours = 8f;
        public const float DefaultWindTransportReturnChance = 0.9f;
        public const float DefaultWindWalkEnabled = 1f;
        public const float DefaultWindWalkHeadwindLoss = 0.8f;
        public const float DefaultWindWalkTailwindGain = 0.25f;
        public const float DefaultWindWalkCrosswindLoss = 0.3f;
        public const float DefaultWindWalkMinFactor = 0.2f;
        public const float DefaultWindWalkMaxFactor = 1.25f;
        public const float DefaultWindWalkCalmSpeed = 4f;
        public const float DefaultWindWalkFlyerAirspeed = 12f;
        public const float DefaultWindWalkFlyerMinFactor = 0.1f;
        public const float DefaultWindWalkFlyerMaxFactor = 2f;
        public const float DefaultWindTransportFlyerFlipFactor = 1.5f;
        public const float DefaultWindTransportCoverCatchChance = 0.25f;
        public const int DefaultJetInletSpreadCells = 3;
        public const float DefaultCompressiblePressure = 1f;
        public const float DefaultCompressibleSkyCoupling = 0.2f;
        public const float DefaultCompressibleAdiabaticFactor = 1f;

        public const float DefaultCompressibleSolver = 1f;

        public const float DefaultCompressibleSorOmega = 0f;
        public const float DefaultCompressibleSorOmegaScale = 1f;

        public const float DefaultCompressibleAdaptive = 0f;
        public const int DefaultCompressibleMinSweeps = 3;
        public const int DefaultCompressibleMaxSweeps = 120;
        public const float DefaultCompressibleSolveTolerance = 0.1f;
        public const float DefaultWindDamageWallPressureScale = 0.0125f;
        public const float DefaultWindTransportJetIngestPawnDamage = 60f;
        public const float DefaultWindTransportJetIngestItemDamage = 0.8f;
        public const float DefaultWindTransportJetIngestJetDamagePawn = 0.3f;
        public const float DefaultWindTransportJetIngestJetDamageItemBase = 0.1f;
        public const float DefaultWindTransportJetIngestJetDamagePerKg = 0.01f;
        public const float DefaultWindTransportJetIngestJetDamageItemMax = 0.4f;
        public const float DefaultWindTransportJetIngestBreakdownChance = 0.5f;
        public const float DefaultWindRouteEnabled = 1f;
        public const float DefaultWindRouteMaxOffset = 500f;
        public const float DefaultWindRouteRefreshTicks = 480f;
        public const float DefaultWindRouteMoveTicks = 13f;
        public const float DefaultWindRouteDestinationGrids = 1f;
        public const float DefaultWindRouteDestinationMinDistance = 12f;
        public const float DefaultWindRouteDestinationCache = 24f;
        public const float DefaultWindRouteDestinationBlock = 4f;
        public const float DefaultWindRouteMaxBuildsPerTick = 4f;
        public const float DefaultWindTransportEnabled = 1f;
        public const float DefaultWindTransportGustFactor = 1.3f;
        public const float DefaultWindTransportFriction = 0.6f;
        public const float DefaultWindTransportDragCoefficient = 1f;
        public const float DefaultWindTransportRatePerHour = 6f;
        public const float DefaultWindTransportRateCap = 60f;
        public const float DefaultWindTransportFlightTimeMax = 1.2f;
        public const float DefaultWindTransportMaxDistance = 12f;
        public const float DefaultWindTransportStorageFactor = 2f;
        public const float DefaultWindTransportCorpseSpeed = 40f;
        public const float DefaultWindTransportLyingFactor = 1.4f;
        public const float DefaultWindTransportDensityTextile = 150f;
        public const float DefaultWindTransportDensityCrate = 250f;
        public const float DefaultWindTransportDensityPlant = 500f;
        public const float DefaultWindTransportDensityFood = 600f;
        public const float DefaultWindTransportDensityLight = 1000f;
        public const float DefaultWindTransportDensityManufactured = 1500f;
        public const float DefaultWindTransportDensityStone = 2500f;
        public const float DefaultWindTransportDensityMetal = 3000f;
        public const float DefaultWindTransportDensityPrecious = 5000f;
        public const float DefaultWindTransportWallJoulesPerHp = 100f;
        public const float DefaultWindTransportItemJoulesPerHp = 50f;
        public const float DefaultWindTransportItemImpactMaxFraction = 0.5f;
        public const float DefaultWindTransportItemLandingMaxFraction = 0.1f;
        public const float DefaultWindTransportRockFactor = 1.2f;
        public const float DefaultWindTransportDebrisJoulesPerHp = 60f;
        public const float DefaultWindTransportDebrisMaxDamage = 25f;
        public const float DefaultWindTransportDebrisHitChance = 0.5f;
        public const float DefaultWindTransportCoverHeightPerFill = 1.5f;
        public const float DefaultWindTransportTreeHeight = 4f;
        public const float DefaultWindTransportTreeCatchChance = 0.25f;
        public const float DefaultWindTransportMaxLaunchesPerCheck = 16f;
        public const float DefaultWindTransportMaxFlyers = 64f;
        public const float DefaultWindTransportSpinDegPerSec = 360f;
        public const float DefaultWindTransportLostHalfLifeDays = 7f;
        public const float DefaultWindTransportLostFindChance = 0.6f;
        public const float DefaultExplosionReferenceTntKg = 0.32f;
        public const float DefaultExplosionEffectRadiusFactor = 2f;
        public const float DefaultExplosionAirMassFactor = 0f;
        public const float DefaultExplosionDamageExponent = 0.75f;
        public const float DefaultExplosionHeatDamageExponent = 0.75f;
        public const float DefaultExplosionCoreRadiusRatio = 0.30f;
        public const float DefaultExplosionMinCoreRadius = 0.65f;
        public const float DefaultExplosionMaxCoreRadius = 4f;
        public const float DefaultExplosionMaxOverpressureKPa = 1200f;
        public const float DefaultExplosionMaxRarefactionKPa = 95f;
        public const float DefaultExplosionMaxWindSpeed = 60f;
        public const float DefaultExplosionAcousticCourant = 0.65f;
        public const float DefaultExplosionAcousticDamping = 0.04f;
        public const float DefaultExplosionUnroofedAcousticDecayPerTick = 0.003f;
        public const float DefaultExplosionAcousticPressureCutoffKPa = 0.05f;
        public const int DefaultExplosionAcousticLifetimeTicks = 90;
        public const float DefaultExplosionAcousticWindGain = 0.06f;
        public const int DefaultExplosionAcousticHandoffDelayTicks = 120;
        public const float DefaultExplosionAcousticHandoffRatePerTick = 0.025f;
        public const float DefaultExplosionPressureResidueDiffusion = 0.18f;
        public const float DefaultExplosionPressureResidueDamping = 0.12f;
        public const float DefaultExplosionUnroofedResidueDecay = 0.15f;
        public const float DefaultExplosionPressureResidueWindResponse = 0.35f;
        public const float DefaultExplosionResidualWindFraction = 0.35f;
        public const float DefaultExplosionAirColumnHeight = 2.5f;
        public const float DefaultExplosionHeatFractionPerVanillaUnit = 0.40f;
        public const float DefaultExplosionMaxTemperatureDelta = 1200f;

        public const float DefaultEnableGroundHeating = 1f;
        public const float DefaultMaxSolarPower = 1.5f;
        public const float DefaultGroundRadiativeRate = 0.005f;
        public const float DefaultGroundOutdoorCouplingRate = 0.05f;
        public const float DefaultGroundSkyRadiativeTemperatureCelsius = -40f;

        public const float DefaultGroundSkinAnchor = 1f;
        public const float DefaultGroundSkinAnchorRate = 0.06f;
        public const float DefaultGroundAnchorReferenceAlbedo = 0.25f;
        public const float DefaultGroundAirConductionRate = 0.15f;
                public const float DefaultRoofedFloorExchangePerTick = 6.8e-4f;
                public const float DefaultRoofedFloorSoilAnchorPerTick = 1.0e-4f;
                public const float DefaultFloorHeatCapacityRatio = 30f;
        public const float DefaultRoofAirHeatingRate = 1.0f;
        public const float DefaultRoofAirCouplingRate = 0.10f;
        public const float DefaultMinLatitudeFactor = 0.2f;

        public const float DefaultCoriolisStrength = 0.04f;

        public const float DefaultEnableTemporalPatches = 1f;
        public const int DefaultPatchSubstepTicks = 6;
        public const int DefaultPatchActivationIntervalTicks = 20;
        public const int DefaultPatchSeedFootprintSize = 8;
        public const int DefaultPatchCouplingWidth = 6;
        public const int DefaultPatchStencilHaloWidth = 2;
        public const int DefaultPatchRetirementCoarseCycles = 3;
        public const float DefaultPatchGlobalFallbackFraction = 0.30f;
        public const float DefaultPatchCflLimitCells = 0.75f;
        public const float DefaultPatchSafeDivergence = 20f;
        public const float DefaultPatchSafeTemperatureStep = 80f;
        public const float DefaultPatchSafeVelocityImpulse = 12f;
        public const float DefaultPatchScalarBoundaryRelaxation = 0.25f;

        public static readonly LocalAtmosphereSettings Default = new LocalAtmosphereSettings
        {
            TimeStep = 1f,
            PressureIterations = 60,
            PressureAccelerationScale = 2f,
            VelocityDiffusion = 0.1f,
            VelocityDamping = 0.5f,
            AmbientWindNudgeFraction = DefaultAmbientWindNudgeFraction,
            TemperatureDiffusion = 0.24f,
            MoistureDiffusion = 0.12f,
            GasDiffusion = DefaultGasDiffusion,
            GasDiffusionIterations = DefaultGasDiffusionIterations,
            OxygenPercent = DefaultOxygenPercent,
            OutdoorOxygenRelaxation = DefaultOutdoorOxygenRelaxation,
            ScalarDiffusionIterations = 3,
            OutdoorHumidityRelaxation = 0.08f,
            VaporCapacityBase = 6.11f,
            EvaporationRate = 0.05f,
            MistEvaporationRate = DefaultMistEvaporationRate,
            WindEvaporationStrength = DefaultWindEvaporationStrength,
            MinimumEvaporationPressurePascals = DefaultMinimumEvaporationPressurePascals,
            MaxPressureEvaporationFactor = DefaultMaxPressureEvaporationFactor,
            CondensationRate = 0.8f,
            LatentHeatPerUnit = 2.5f,
            MaxLatentHeatTemperatureDeltaCelsius = DefaultMaxLatentHeatTemperatureDeltaCelsius,
            ConfinedThermalPressureGain = 0.060f,
            UnroofedThermalPressureLoss = 0.1f,
            AmbientTemperatureCelsius = 20f,
            AmbientWindSpeed = 0f,
            AmbientWindNorthSpeed = 0f,
            MaxWindSpeed = DefaultMaxWindSpeedMetersPerSecond,
            MaxMistDensity = DefaultMaxMistDensity,
            OutdoorMistDissipation = DefaultOutdoorMistDissipation,
            MaxHumidityModelTemperatureCelsius = DefaultMaxHumidityModelTemperatureCelsius,
            OpenBoundaryBandWidth = DefaultOpenBoundaryBandWidth,
            BoundaryPressureRelaxation = DefaultBoundaryPressureRelaxation,
            BoundaryVelocityRelaxation = DefaultBoundaryVelocityRelaxation,
            MinimumTemperatureCelsius = DefaultMinimumTemperatureCelsius,
            MinimumVaporCapacity = DefaultMinimumVaporCapacity,
            MagnusTetensNumerator = DefaultMagnusTetensNumerator,
            MagnusTetensDenominatorOffset = DefaultMagnusTetensDenominatorOffset,
            NonRainAmbientHumidityScale = DefaultNonRainAmbientHumidityScale,
            OutdoorTemperatureRelaxation = DefaultOutdoorTemperatureRelaxation,
            ThermalPressureTemperatureThreshold = DefaultThermalPressureTemperatureThreshold,
            MistPawnEffectIntervalTicks = DefaultMistPawnEffectIntervalTicks,
            DenseMistThoughtThresholdRatio = DefaultDenseMistThoughtThresholdRatio,
            MistVisibilityThresholdRatio = DefaultMistVisibilityThresholdRatio,
            MinimumMistVisibilityFactor = DefaultMinimumMistVisibilityFactor,
            MistCondensationSupersaturationRatio = DefaultMistCondensationSupersaturationRatio,
            MistEvaporationHumidityRatio = DefaultMistEvaporationHumidityRatio,
            MistMinimumPhaseChange = DefaultMistMinimumPhaseChange,
            MistNumericalFloor = DefaultMistNumericalFloor,
            MistRenderZeroDensity = DefaultMistRenderZeroDensity,
            MistRenderFullDensity = DefaultMistRenderFullDensity,
            MistGameplayReleaseRatio = DefaultMistGameplayReleaseRatio,
            BlindSmokeDissipationPerTick = DefaultBlindSmokeDissipationPerTick,
            ToxGasDissipationPerTick = DefaultToxGasDissipationPerTick,
            RotStinkDissipationPerTick = DefaultRotStinkDissipationPerTick,
            DeadlifeDustDissipationPerTick = DefaultDeadlifeDustDissipationPerTick,
            VacuumGasDissipationPerTickFactor = DefaultVacuumGasDissipationPerTickFactor,
            RainHumidityThreshold = DefaultRainHumidityThreshold,
            HeatEqualizationMultiplier = DefaultHeatEqualizationMultiplier,
            WindDamageEnabled = DefaultWindDamageEnabled,
            WindDamageCheckIntervalTicks = DefaultWindDamageCheckIntervalTicks,
            WindDamageBaseSpeed = DefaultWindDamageBaseSpeed,
            WindDamageSpeedPerHitPoint = DefaultWindDamageSpeedPerHitPoint,
            WindDamageRatePerHour = DefaultWindDamageRatePerHour,
            WindDamageChunkMin = DefaultWindDamageChunkMin,
            WindDamageChunkMax = DefaultWindDamageChunkMax,
            WindDamageGlancingFactor = DefaultWindDamageGlancingFactor,
            WindDamageGustFactor = DefaultWindDamageGustFactor,
            WindDamageShareBeta = DefaultWindDamageShareBeta,
            WindDamageCapacityExponent = DefaultWindDamageCapacityExponent,
            WindDamageMinCapacity = DefaultWindDamageMinCapacity,
            WindDamageDoorShare = DefaultWindDamageDoorShare,
            WindDamageStormStartSweeps = DefaultWindDamageStormStartSweeps,
            WindDamageMaxEventsPerCheck = DefaultWindDamageMaxEventsPerCheck,
            WindDamageRefundFraction = DefaultWindDamageRefundFraction,
            WindDamagePassablesEnabled = DefaultWindDamagePassablesEnabled,
            WindDamagePassableBaseSpeed = DefaultWindDamagePassableBaseSpeed,
            WindDamagePassableSpeedPerHitPoint = DefaultWindDamagePassableSpeedPerHitPoint,
            WindDamageMinFillPercent = DefaultWindDamageMinFillPercent,
            WindDamageOpenDoorFill = DefaultWindDamageOpenDoorFill,
            WindDamageGustLoad = DefaultWindDamageGustLoad,
            WindDamageDragCoefficient = DefaultWindDamageDragCoefficient,
            WindDamageFriction = DefaultWindDamageFriction,
            WindDamageAnchorLight = DefaultWindDamageAnchorLight,
            WindDamageAnchorMedium = DefaultWindDamageAnchorMedium,
            WindDamageAnchorHeavy = DefaultWindDamageAnchorHeavy,
            WindDamageTumbleDamageMin = DefaultWindDamageTumbleDamageMin,
            WindDamageTumbleDamageMax = DefaultWindDamageTumbleDamageMax,
            WindDamageSalvageChance = DefaultWindDamageSalvageChance,
            WindDamageSalvageHitPointFraction = DefaultWindDamageSalvageHitPointFraction,
            WindDamageUprootChance = DefaultWindDamageUprootChance,
            WindDamageUprootRainMultiplier = DefaultWindDamageUprootRainMultiplier,
            WindDamageFallenTimberFraction = DefaultWindDamageFallenTimberFraction,
            WindDamageCarryCellsPerSpeed = DefaultWindDamageCarryCellsPerSpeed,
            WindDamagePlantListStormSpeed = DefaultWindDamagePlantListStormSpeed,
            WindDamagePlantExposureFactor = DefaultWindDamagePlantExposureFactor,
            WindDamageWildPlantExposure = DefaultWindDamageWildPlantExposure,
            WindDamageMaxWildEventsPerCheck = DefaultWindDamageMaxWildEventsPerCheck,
            WindDamageRoofsEnabled = DefaultWindDamageRoofsEnabled,
            WindDamageRoofRatingSpeed = DefaultWindDamageRoofRatingSpeed,
            WindDamageRoofUnderCoefficient = DefaultWindDamageRoofUnderCoefficient,
            WindDamageRoofEdgeCoefficient = DefaultWindDamageRoofEdgeCoefficient,
            WindDamageRoofMinSupport = DefaultWindDamageRoofMinSupport,
            WindDamageRoofDeadLoadPa = DefaultWindDamageRoofDeadLoadPa,
            WindDamageRoofRatePerHour = DefaultWindDamageRoofRatePerHour,
            WindDamageRoofPressureScale = DefaultWindDamageRoofPressureScale,
            WindDamageMaxRoofEventsPerCheck = DefaultWindDamageMaxRoofEventsPerCheck,
            WindDamageRoofDebrisCarryCells = DefaultWindDamageRoofDebrisCarryCells,
            WindDamageRoofEffectTicks = DefaultWindDamageRoofEffectTicks,
            WindDamageMaxRoofEffectsPerCheck = DefaultWindDamageMaxRoofEffectsPerCheck,
            WindDamageRoofCornerCoefficient = DefaultWindDamageRoofCornerCoefficient,
            WindDamageRoofGustFactor = DefaultWindDamageRoofGustFactor,
            PlantSwayEnabled = DefaultPlantSwayEnabled,
            PlantSwayUpdateIntervalTicks = DefaultPlantSwayUpdateIntervalTicks,
            PlantSwayDirtyStepSeconds = DefaultPlantSwayDirtyStepSeconds,
            PlantSwaySectionsPerStep = DefaultPlantSwaySectionsPerStep,
            PlantSwayReferenceSpeed = DefaultPlantSwayReferenceSpeed,
            PlantSwayLevel1Speed = DefaultPlantSwayLevel1Speed,
            PlantSwayLevel2Speed = DefaultPlantSwayLevel2Speed,
            PlantSwayLevel3Speed = DefaultPlantSwayLevel3Speed,
            PlantSwayHysteresis = DefaultPlantSwayHysteresis,
            PlantSwayMinHoldTicks = DefaultPlantSwayMinHoldTicks,
            PlantSwayAmplitudeCalm = DefaultPlantSwayAmplitudeCalm,
            PlantSwayAmplitudeBreeze = DefaultPlantSwayAmplitudeBreeze,
            PlantSwayAmplitudeStrong = DefaultPlantSwayAmplitudeStrong,
            PlantSwayAmplitudeStorm = DefaultPlantSwayAmplitudeStorm,
            PlantSwayLeanBreeze = DefaultPlantSwayLeanBreeze,
            PlantSwayLeanStrong = DefaultPlantSwayLeanStrong,
            PlantSwayLeanStorm = DefaultPlantSwayLeanStorm,
            PlantSwayLeanZShare = DefaultPlantSwayLeanZShare,
            PlantSwayPhaseFloor = DefaultPlantSwayPhaseFloor,
            PlantSwayShaderEnabled = DefaultPlantSwayShaderEnabled,
            PlantSwayShaderLeanScale = DefaultPlantSwayShaderLeanScale,
            PlantSwayShaderGustCells = DefaultPlantSwayShaderGustCells,
            PlantSwayShaderGustFrequency = DefaultPlantSwayShaderGustFrequency,
            PlantSwayPhaseStorm = DefaultPlantSwayPhaseStorm,
            PlantSwayShaderAlign = DefaultPlantSwayShaderAlign,
            PlantSwayShaderGustSpeed = DefaultPlantSwayShaderGustSpeed,
            PlantSwayShaderWindCells = DefaultPlantSwayShaderWindCells,
            PlantSwayExtremeSpeed = DefaultPlantSwayExtremeSpeed,
            PlantSwayLeanExtreme = DefaultPlantSwayLeanExtreme,
            PlantSwayShaderGustExtreme = DefaultPlantSwayShaderGustExtreme,
            PlantSwayResponseTicks = DefaultPlantSwayResponseTicks,
            WindTransportPawnStaggerSpeed = DefaultWindTransportPawnStaggerSpeed,
            WindTransportPawnKnockdownSpeed = DefaultWindTransportPawnKnockdownSpeed,
            WindTransportPawnThrowSpeed = DefaultWindTransportPawnThrowSpeed,
            WindTransportPawnMaxDistance = DefaultWindTransportPawnMaxDistance,
            WindTransportPawnJoulesPerHp = DefaultWindTransportPawnJoulesPerHp,
            WindTransportMaxThrowsPerCheck = DefaultWindTransportMaxThrowsPerCheck,
            WindTransportStaggerTicks = DefaultWindTransportStaggerTicks,
            WindTransportStunMinTicks = DefaultWindTransportStunMinTicks,
            WindTransportStunMaxTicks = DefaultWindTransportStunMaxTicks,
            WindTransportLieMinTicks = DefaultWindTransportLieMinTicks,
            WindTransportLieMaxTicks = DefaultWindTransportLieMaxTicks,
            WindTransportReturnMinHours = DefaultWindTransportReturnMinHours,
            WindTransportReturnMaxHours = DefaultWindTransportReturnMaxHours,
            WindTransportReturnChance = DefaultWindTransportReturnChance,
            WindWalkEnabled = DefaultWindWalkEnabled,
            WindWalkHeadwindLoss = DefaultWindWalkHeadwindLoss,
            WindWalkTailwindGain = DefaultWindWalkTailwindGain,
            WindWalkCrosswindLoss = DefaultWindWalkCrosswindLoss,
            WindWalkMinFactor = DefaultWindWalkMinFactor,
            WindWalkMaxFactor = DefaultWindWalkMaxFactor,
            WindWalkCalmSpeed = DefaultWindWalkCalmSpeed,
            WindWalkFlyerAirspeed = DefaultWindWalkFlyerAirspeed,
            WindWalkFlyerMinFactor = DefaultWindWalkFlyerMinFactor,
            WindWalkFlyerMaxFactor = DefaultWindWalkFlyerMaxFactor,
            WindTransportFlyerFlipFactor = DefaultWindTransportFlyerFlipFactor,
            WindTransportCoverCatchChance = DefaultWindTransportCoverCatchChance,
            JetInletSpreadCells = DefaultJetInletSpreadCells,
            CompressiblePressure = DefaultCompressiblePressure,
            CompressibleSkyCoupling = DefaultCompressibleSkyCoupling,
            CompressibleAdiabaticFactor = DefaultCompressibleAdiabaticFactor,
            CompressibleSolver = DefaultCompressibleSolver,
            CompressibleSorOmega = DefaultCompressibleSorOmega,
            CompressibleSorOmegaScale = DefaultCompressibleSorOmegaScale,
            CompressibleAdaptive = DefaultCompressibleAdaptive,
            CompressibleMinSweeps = DefaultCompressibleMinSweeps,
            CompressibleMaxSweeps = DefaultCompressibleMaxSweeps,
            CompressibleSolveTolerance = DefaultCompressibleSolveTolerance,
            WindDamageWallPressureScale = DefaultWindDamageWallPressureScale,
            WindTransportJetIngestPawnDamage = DefaultWindTransportJetIngestPawnDamage,
            WindTransportJetIngestItemDamage = DefaultWindTransportJetIngestItemDamage,
            WindTransportJetIngestJetDamagePawn = DefaultWindTransportJetIngestJetDamagePawn,
            WindTransportJetIngestJetDamageItemBase = DefaultWindTransportJetIngestJetDamageItemBase,
            WindTransportJetIngestJetDamagePerKg = DefaultWindTransportJetIngestJetDamagePerKg,
            WindTransportJetIngestJetDamageItemMax = DefaultWindTransportJetIngestJetDamageItemMax,
            WindTransportJetIngestBreakdownChance = DefaultWindTransportJetIngestBreakdownChance,
            WindRouteEnabled = DefaultWindRouteEnabled,
            WindRouteMaxOffset = DefaultWindRouteMaxOffset,
            WindRouteRefreshTicks = DefaultWindRouteRefreshTicks,
            WindRouteMoveTicks = DefaultWindRouteMoveTicks,
            WindRouteDestinationGrids = DefaultWindRouteDestinationGrids,
            WindRouteDestinationMinDistance = DefaultWindRouteDestinationMinDistance,
            WindRouteDestinationCache = DefaultWindRouteDestinationCache,
            WindRouteDestinationBlock = DefaultWindRouteDestinationBlock,
            WindRouteMaxBuildsPerTick = DefaultWindRouteMaxBuildsPerTick,
            WindTransportEnabled = DefaultWindTransportEnabled,
            WindTransportGustFactor = DefaultWindTransportGustFactor,
            WindTransportFriction = DefaultWindTransportFriction,
            WindTransportDragCoefficient = DefaultWindTransportDragCoefficient,
            WindTransportRatePerHour = DefaultWindTransportRatePerHour,
            WindTransportRateCap = DefaultWindTransportRateCap,
            WindTransportFlightTimeMax = DefaultWindTransportFlightTimeMax,
            WindTransportMaxDistance = DefaultWindTransportMaxDistance,
            WindTransportStorageFactor = DefaultWindTransportStorageFactor,
            WindTransportCorpseSpeed = DefaultWindTransportCorpseSpeed,
            WindTransportLyingFactor = DefaultWindTransportLyingFactor,
            WindTransportDensityTextile = DefaultWindTransportDensityTextile,
            WindTransportDensityCrate = DefaultWindTransportDensityCrate,
            WindTransportDensityPlant = DefaultWindTransportDensityPlant,
            WindTransportDensityFood = DefaultWindTransportDensityFood,
            WindTransportDensityLight = DefaultWindTransportDensityLight,
            WindTransportDensityManufactured = DefaultWindTransportDensityManufactured,
            WindTransportDensityStone = DefaultWindTransportDensityStone,
            WindTransportDensityMetal = DefaultWindTransportDensityMetal,
            WindTransportDensityPrecious = DefaultWindTransportDensityPrecious,
            WindTransportWallJoulesPerHp = DefaultWindTransportWallJoulesPerHp,
            WindTransportItemJoulesPerHp = DefaultWindTransportItemJoulesPerHp,
            WindTransportItemImpactMaxFraction = DefaultWindTransportItemImpactMaxFraction,
            WindTransportItemLandingMaxFraction = DefaultWindTransportItemLandingMaxFraction,
            WindTransportRockFactor = DefaultWindTransportRockFactor,
            WindTransportDebrisJoulesPerHp = DefaultWindTransportDebrisJoulesPerHp,
            WindTransportDebrisMaxDamage = DefaultWindTransportDebrisMaxDamage,
            WindTransportDebrisHitChance = DefaultWindTransportDebrisHitChance,
            WindTransportCoverHeightPerFill = DefaultWindTransportCoverHeightPerFill,
            WindTransportTreeHeight = DefaultWindTransportTreeHeight,
            WindTransportTreeCatchChance = DefaultWindTransportTreeCatchChance,
            WindTransportMaxLaunchesPerCheck = DefaultWindTransportMaxLaunchesPerCheck,
            WindTransportMaxFlyers = DefaultWindTransportMaxFlyers,
            WindTransportSpinDegPerSec = DefaultWindTransportSpinDegPerSec,
            WindTransportLostHalfLifeDays = DefaultWindTransportLostHalfLifeDays,
            WindTransportLostFindChance = DefaultWindTransportLostFindChance,
            ExplosionReferenceTntKg = DefaultExplosionReferenceTntKg,
            ExplosionEffectRadiusFactor = DefaultExplosionEffectRadiusFactor,
            ExplosionAirMassFactor = DefaultExplosionAirMassFactor,
            ExplosionDamageExponent = DefaultExplosionDamageExponent,
            ExplosionHeatDamageExponent = DefaultExplosionHeatDamageExponent,
            ExplosionCoreRadiusRatio = DefaultExplosionCoreRadiusRatio,
            ExplosionMinCoreRadius = DefaultExplosionMinCoreRadius,
            ExplosionMaxCoreRadius = DefaultExplosionMaxCoreRadius,
            ExplosionMaxOverpressureKPa = DefaultExplosionMaxOverpressureKPa,
            ExplosionMaxRarefactionKPa = DefaultExplosionMaxRarefactionKPa,
            ExplosionMaxWindSpeed = DefaultExplosionMaxWindSpeed,
            ExplosionAcousticCourant = DefaultExplosionAcousticCourant,
            ExplosionAcousticDamping = DefaultExplosionAcousticDamping,
            ExplosionUnroofedAcousticDecayPerTick = DefaultExplosionUnroofedAcousticDecayPerTick,
            ExplosionAcousticPressureCutoffKPa = DefaultExplosionAcousticPressureCutoffKPa,
            ExplosionAcousticLifetimeTicks = DefaultExplosionAcousticLifetimeTicks,
            ExplosionAcousticWindGain = DefaultExplosionAcousticWindGain,
            ExplosionAcousticHandoffDelayTicks = DefaultExplosionAcousticHandoffDelayTicks,
            ExplosionAcousticHandoffRatePerTick = DefaultExplosionAcousticHandoffRatePerTick,
            ExplosionPressureResidueDiffusion = DefaultExplosionPressureResidueDiffusion,
            ExplosionPressureResidueDamping = DefaultExplosionPressureResidueDamping,
            ExplosionUnroofedResidueDecay = DefaultExplosionUnroofedResidueDecay,
            ExplosionPressureResidueWindResponse = DefaultExplosionPressureResidueWindResponse,
            ExplosionResidualWindFraction = DefaultExplosionResidualWindFraction,
            ExplosionAirColumnHeight = DefaultExplosionAirColumnHeight,
            ExplosionHeatFractionPerVanillaUnit = DefaultExplosionHeatFractionPerVanillaUnit,
            ExplosionMaxTemperatureDelta = DefaultExplosionMaxTemperatureDelta,
            EnableGroundHeating = DefaultEnableGroundHeating,
            MaxSolarPower = DefaultMaxSolarPower,
            GroundRadiativeRate = DefaultGroundRadiativeRate,
            GroundOutdoorCouplingRate = DefaultGroundOutdoorCouplingRate,
            GroundSkyRadiativeTemperatureCelsius = DefaultGroundSkyRadiativeTemperatureCelsius,
            GroundSkinAnchor = DefaultGroundSkinAnchor,
            GroundSkinAnchorRate = DefaultGroundSkinAnchorRate,
            GroundAnchorReferenceAlbedo = DefaultGroundAnchorReferenceAlbedo,
            GroundAirConductionRate = DefaultGroundAirConductionRate,
            RoofedFloorExchangePerTick = DefaultRoofedFloorExchangePerTick,
            RoofedFloorSoilAnchorPerTick = DefaultRoofedFloorSoilAnchorPerTick,
            SubsurfaceSoilTemperatureCelsius = 20f,
            SubsurfaceSoilAnchorValid = 0f,
            FloorHeatCapacityRatio = DefaultFloorHeatCapacityRatio,
            RoofAirHeatingRate = DefaultRoofAirHeatingRate,
            RoofAirCouplingRate = DefaultRoofAirCouplingRate,
            MinLatitudeFactor = DefaultMinLatitudeFactor,
            CoriolisStrength = DefaultCoriolisStrength,
            CoriolisParameter = 0f,
            EnableTemporalPatches = DefaultEnableTemporalPatches,
            PatchSubstepTicks = DefaultPatchSubstepTicks,
            PatchActivationIntervalTicks = DefaultPatchActivationIntervalTicks,
            PatchSeedFootprintSize = DefaultPatchSeedFootprintSize,
            PatchCouplingWidth = DefaultPatchCouplingWidth,
            PatchStencilHaloWidth = DefaultPatchStencilHaloWidth,
            PatchRetirementCoarseCycles = DefaultPatchRetirementCoarseCycles,
            PatchGlobalFallbackFraction = DefaultPatchGlobalFallbackFraction,
            PatchCflLimitCells = DefaultPatchCflLimitCells,
            PatchSafeDivergence = DefaultPatchSafeDivergence,
            PatchSafeTemperatureStep = DefaultPatchSafeTemperatureStep,
            PatchSafeVelocityImpulse = DefaultPatchSafeVelocityImpulse,
            PatchScalarBoundaryRelaxation = DefaultPatchScalarBoundaryRelaxation
        };

        public float TimeStep { get; set; }

        public int PressureIterations { get; set; }

        public float PressureAccelerationScale { get; set; }

        public float VelocityDiffusion { get; set; }

        public float VelocityDamping { get; set; }
        public float AmbientWindNudgeFraction { get; set; }

        public float TemperatureDiffusion { get; set; }

        public float MoistureDiffusion { get; set; }

        public float GasDiffusion { get; set; }

        public int GasDiffusionIterations { get; set; }

        public int OxygenPercent { get; set; }

        public float OutdoorOxygenRelaxation { get; set; }

        public int ScalarDiffusionIterations { get; set; }

        public float OutdoorHumidityRelaxation { get; set; }

        public float VaporCapacityBase { get; set; }

        public float EvaporationRate { get; set; }

        public float MistEvaporationRate { get; set; }

        public float WindEvaporationStrength { get; set; }

        public float MinimumEvaporationPressurePascals { get; set; }

        public float MaxPressureEvaporationFactor { get; set; }

        public float CondensationRate { get; set; }

        public float LatentHeatPerUnit { get; set; }

        public float MaxLatentHeatTemperatureDeltaCelsius { get; set; }

        public float ConfinedThermalPressureGain { get; set; }

        public float UnroofedThermalPressureLoss { get; set; }

        public float AmbientTemperatureCelsius { get; set; }

        public float AmbientWindSpeed { get; set; }

                public float AmbientWindNorthSpeed { get; set; }

        public float MaxWindSpeed { get; set; }

        public float MaxMistDensity { get; set; }

        public float OutdoorMistDissipation { get; set; }

        public float MaxHumidityModelTemperatureCelsius { get; set; }

        public int OpenBoundaryBandWidth { get; set; }

        public float BoundaryPressureRelaxation { get; set; }

        public float BoundaryVelocityRelaxation { get; set; }

        public float MinimumTemperatureCelsius { get; set; }

        public float MinimumVaporCapacity { get; set; }

        public float MagnusTetensNumerator { get; set; }

        public float MagnusTetensDenominatorOffset { get; set; }

        public float NonRainAmbientHumidityScale { get; set; }

        public float OutdoorTemperatureRelaxation { get; set; }

        public float ThermalPressureTemperatureThreshold { get; set; }

        public int MistPawnEffectIntervalTicks { get; set; }

        public float DenseMistThoughtThresholdRatio { get; set; }

        public float MistVisibilityThresholdRatio { get; set; }

        public float MinimumMistVisibilityFactor { get; set; }

        public float MistCondensationSupersaturationRatio { get; set; }
        public float MistEvaporationHumidityRatio { get; set; }
        public float MistMinimumPhaseChange { get; set; }
        public float MistNumericalFloor { get; set; }
        public float MistRenderZeroDensity { get; set; }
        public float MistRenderFullDensity { get; set; }
        public float MistGameplayReleaseRatio { get; set; }

        public float BlindSmokeDissipationPerTick { get; set; }

        public float ToxGasDissipationPerTick { get; set; }

        public float RotStinkDissipationPerTick { get; set; }

        public float DeadlifeDustDissipationPerTick { get; set; }

        public float VacuumGasDissipationPerTickFactor { get; set; }

        public float RainHumidityThreshold { get; set; }

        public float HeatEqualizationMultiplier { get; set; }

        public float WindDamageEnabled { get; set; }
        public int WindDamageCheckIntervalTicks { get; set; }
        public float WindDamageBaseSpeed { get; set; }
        public float WindDamageSpeedPerHitPoint { get; set; }
        public float WindDamageRatePerHour { get; set; }
        public float WindDamageChunkMin { get; set; }
        public float WindDamageChunkMax { get; set; }
        public float WindDamageGlancingFactor { get; set; }
        public float WindDamageGustFactor { get; set; }
        public float WindDamageShareBeta { get; set; }
        public float WindDamageCapacityExponent { get; set; }
        public float WindDamageMinCapacity { get; set; }
        public float WindDamageDoorShare { get; set; }
        public int WindDamageStormStartSweeps { get; set; }
        public int WindDamageMaxEventsPerCheck { get; set; }
        public float WindDamageRefundFraction { get; set; }
        public float WindDamagePassablesEnabled { get; set; }
        public float WindDamagePassableBaseSpeed { get; set; }
        public float WindDamagePassableSpeedPerHitPoint { get; set; }
        public float WindDamageMinFillPercent { get; set; }
        public float WindDamageOpenDoorFill { get; set; }
        public float WindDamageGustLoad { get; set; }
        public float WindDamageDragCoefficient { get; set; }
        public float WindDamageFriction { get; set; }
        public float WindDamageAnchorLight { get; set; }
        public float WindDamageAnchorMedium { get; set; }
        public float WindDamageAnchorHeavy { get; set; }
        public float WindDamageTumbleDamageMin { get; set; }
        public float WindDamageTumbleDamageMax { get; set; }
        public float WindDamageSalvageChance { get; set; }
        public float WindDamageSalvageHitPointFraction { get; set; }
        public float WindDamageUprootChance { get; set; }
        public float WindDamageUprootRainMultiplier { get; set; }
        public float WindDamageFallenTimberFraction { get; set; }
        public float WindDamageCarryCellsPerSpeed { get; set; }
        public float WindDamagePlantListStormSpeed { get; set; }
        public float WindDamagePlantExposureFactor { get; set; }
        public float WindDamageWildPlantExposure { get; set; }
        public int WindDamageMaxWildEventsPerCheck { get; set; }
        public float WindDamageRoofsEnabled { get; set; }
        public float WindDamageRoofRatingSpeed { get; set; }
        public float WindDamageRoofUnderCoefficient { get; set; }
        public float WindDamageRoofEdgeCoefficient { get; set; }
        public float WindDamageRoofMinSupport { get; set; }
        public float WindDamageRoofDeadLoadPa { get; set; }
        public float WindDamageRoofRatePerHour { get; set; }
        public float WindDamageRoofPressureScale { get; set; }
        public int WindDamageMaxRoofEventsPerCheck { get; set; }
        public float WindDamageRoofDebrisCarryCells { get; set; }
        public int WindDamageRoofEffectTicks { get; set; }
        public int WindDamageMaxRoofEffectsPerCheck { get; set; }
        public float WindDamageRoofCornerCoefficient { get; set; }
        public float WindDamageRoofGustFactor { get; set; }
        public float PlantSwayEnabled { get; set; }
        public int PlantSwayUpdateIntervalTicks { get; set; }
        public float PlantSwayDirtyStepSeconds { get; set; }
        public int PlantSwaySectionsPerStep { get; set; }
        public float PlantSwayReferenceSpeed { get; set; }
        public float PlantSwayLevel1Speed { get; set; }
        public float PlantSwayLevel2Speed { get; set; }
        public float PlantSwayLevel3Speed { get; set; }
        public float PlantSwayHysteresis { get; set; }
        public int PlantSwayMinHoldTicks { get; set; }
        public float PlantSwayAmplitudeCalm { get; set; }
        public float PlantSwayAmplitudeBreeze { get; set; }
        public float PlantSwayAmplitudeStrong { get; set; }
        public float PlantSwayAmplitudeStorm { get; set; }
        public float PlantSwayLeanBreeze { get; set; }
        public float PlantSwayLeanStrong { get; set; }
        public float PlantSwayLeanStorm { get; set; }
        public float PlantSwayLeanZShare { get; set; }
        public float PlantSwayPhaseFloor { get; set; }
        public float PlantSwayShaderEnabled { get; set; }
        public float PlantSwayShaderLeanScale { get; set; }
        public float PlantSwayShaderGustCells { get; set; }
        public float PlantSwayShaderGustFrequency { get; set; }
        public float PlantSwayPhaseStorm { get; set; }
        public float PlantSwayShaderAlign { get; set; }
        public float PlantSwayShaderGustSpeed { get; set; }
        public float PlantSwayShaderWindCells { get; set; }
        public float PlantSwayExtremeSpeed { get; set; }
        public float PlantSwayLeanExtreme { get; set; }
        public float PlantSwayShaderGustExtreme { get; set; }
        public float PlantSwayResponseTicks { get; set; }
        public float WindTransportPawnStaggerSpeed { get; set; }
        public float WindTransportPawnKnockdownSpeed { get; set; }
        public float WindTransportPawnThrowSpeed { get; set; }
        public float WindTransportPawnMaxDistance { get; set; }
        public float WindTransportPawnJoulesPerHp { get; set; }
        public float WindTransportMaxThrowsPerCheck { get; set; }
        public float WindTransportStaggerTicks { get; set; }
        public float WindTransportStunMinTicks { get; set; }
        public float WindTransportStunMaxTicks { get; set; }
        public float WindTransportLieMinTicks { get; set; }
        public float WindTransportLieMaxTicks { get; set; }
        public float WindTransportReturnMinHours { get; set; }
        public float WindTransportReturnMaxHours { get; set; }
        public float WindTransportReturnChance { get; set; }
        public float WindWalkEnabled { get; set; }
        public float WindWalkHeadwindLoss { get; set; }
        public float WindWalkTailwindGain { get; set; }
        public float WindWalkCrosswindLoss { get; set; }
        public float WindWalkMinFactor { get; set; }
        public float WindWalkMaxFactor { get; set; }
        public float WindWalkCalmSpeed { get; set; }
        public float WindWalkFlyerAirspeed { get; set; }
        public float WindWalkFlyerMinFactor { get; set; }
        public float WindWalkFlyerMaxFactor { get; set; }
        public float WindTransportFlyerFlipFactor { get; set; }
        public float WindTransportCoverCatchChance { get; set; }
        public int JetInletSpreadCells { get; set; }
        public float CompressiblePressure { get; set; }
        public float CompressibleSkyCoupling { get; set; }
        public float CompressibleAdiabaticFactor { get; set; }
        public float CompressibleSolver { get; set; }
        public float CompressibleSorOmega { get; set; }
        public float CompressibleSorOmegaScale { get; set; }
        public float CompressibleAdaptive { get; set; }
        public int CompressibleMinSweeps { get; set; }
        public int CompressibleMaxSweeps { get; set; }
        public float CompressibleSolveTolerance { get; set; }
        public float WindDamageWallPressureScale { get; set; }
        public float WindTransportJetIngestPawnDamage { get; set; }
        public float WindTransportJetIngestItemDamage { get; set; }
        public float WindTransportJetIngestJetDamagePawn { get; set; }
        public float WindTransportJetIngestJetDamageItemBase { get; set; }
        public float WindTransportJetIngestJetDamagePerKg { get; set; }
        public float WindTransportJetIngestJetDamageItemMax { get; set; }
        public float WindTransportJetIngestBreakdownChance { get; set; }
        public float WindRouteEnabled { get; set; }
        public float WindRouteMaxOffset { get; set; }
        public float WindRouteRefreshTicks { get; set; }
        public float WindRouteMoveTicks { get; set; }
        public float WindRouteDestinationGrids { get; set; }
        public float WindRouteDestinationMinDistance { get; set; }
        public float WindRouteDestinationCache { get; set; }
        public float WindRouteDestinationBlock { get; set; }
        public float WindRouteMaxBuildsPerTick { get; set; }
        public float WindTransportEnabled { get; set; }
        public float WindTransportGustFactor { get; set; }
        public float WindTransportFriction { get; set; }
        public float WindTransportDragCoefficient { get; set; }
        public float WindTransportRatePerHour { get; set; }
        public float WindTransportRateCap { get; set; }
        public float WindTransportFlightTimeMax { get; set; }
        public float WindTransportMaxDistance { get; set; }
        public float WindTransportStorageFactor { get; set; }
        public float WindTransportCorpseSpeed { get; set; }
        public float WindTransportLyingFactor { get; set; }
        public float WindTransportDensityTextile { get; set; }
        public float WindTransportDensityCrate { get; set; }
        public float WindTransportDensityPlant { get; set; }
        public float WindTransportDensityFood { get; set; }
        public float WindTransportDensityLight { get; set; }
        public float WindTransportDensityManufactured { get; set; }
        public float WindTransportDensityStone { get; set; }
        public float WindTransportDensityMetal { get; set; }
        public float WindTransportDensityPrecious { get; set; }
        public float WindTransportWallJoulesPerHp { get; set; }
        public float WindTransportItemJoulesPerHp { get; set; }
        public float WindTransportItemImpactMaxFraction { get; set; }
        public float WindTransportItemLandingMaxFraction { get; set; }
        public float WindTransportRockFactor { get; set; }
        public float WindTransportDebrisJoulesPerHp { get; set; }
        public float WindTransportDebrisMaxDamage { get; set; }
        public float WindTransportDebrisHitChance { get; set; }
        public float WindTransportCoverHeightPerFill { get; set; }
        public float WindTransportTreeHeight { get; set; }
        public float WindTransportTreeCatchChance { get; set; }
        public float WindTransportMaxLaunchesPerCheck { get; set; }
        public float WindTransportMaxFlyers { get; set; }
        public float WindTransportSpinDegPerSec { get; set; }
        public float WindTransportLostHalfLifeDays { get; set; }
        public float WindTransportLostFindChance { get; set; }

        public float ExplosionReferenceTntKg { get; set; }
        public float ExplosionEffectRadiusFactor { get; set; }
        public float ExplosionAirMassFactor { get; set; }
        public float ExplosionDamageExponent { get; set; }
        public float ExplosionHeatDamageExponent { get; set; }
        public float ExplosionCoreRadiusRatio { get; set; }
        public float ExplosionMinCoreRadius { get; set; }
        public float ExplosionMaxCoreRadius { get; set; }
        public float ExplosionMaxOverpressureKPa { get; set; }
        public float ExplosionMaxRarefactionKPa { get; set; }
        public float ExplosionMaxWindSpeed { get; set; }
        public float ExplosionAcousticCourant { get; set; }
        public float ExplosionAcousticDamping { get; set; }
        public float ExplosionUnroofedAcousticDecayPerTick { get; set; }
        public float ExplosionAcousticPressureCutoffKPa { get; set; }
        public int ExplosionAcousticLifetimeTicks { get; set; }
        public float ExplosionAcousticWindGain { get; set; }
        public int ExplosionAcousticHandoffDelayTicks { get; set; }
        public float ExplosionAcousticHandoffRatePerTick { get; set; }
        public float ExplosionPressureResidueDiffusion { get; set; }
        public float ExplosionPressureResidueDamping { get; set; }
        public float ExplosionUnroofedResidueDecay { get; set; }
        public float ExplosionPressureResidueWindResponse { get; set; }
        public float ExplosionResidualWindFraction { get; set; }
        public float ExplosionAirColumnHeight { get; set; }
        public float ExplosionHeatFractionPerVanillaUnit { get; set; }
        public float ExplosionMaxTemperatureDelta { get; set; }

        public float EnableGroundHeating { get; set; }

                public float MaxSolarPower { get; set; }

                public float GroundRadiativeRate { get; set; }

                public float GroundOutdoorCouplingRate { get; set; }

                public float GroundSkyRadiativeTemperatureCelsius { get; set; }
        public float GroundSkinAnchor { get; set; }
        public float GroundSkinAnchorRate { get; set; }
        public float GroundAnchorReferenceAlbedo { get; set; }
                public float GroundSkinExcessCelsius { get; set; }
        public float GroundSkinExcessValid { get; set; }

                public float GroundAirConductionRate { get; set; }
                public float RoofedFloorExchangePerTick { get; set; }
                public float RoofedFloorSoilAnchorPerTick { get; set; }
                public float SubsurfaceSoilTemperatureCelsius { get; set; }
                public float SubsurfaceSoilAnchorValid { get; set; }
                public float FloorHeatCapacityRatio { get; set; }

                public float RoofAirHeatingRate { get; set; }

                public float RoofAirCouplingRate { get; set; }

                public float MinLatitudeFactor { get; set; }

                public float CoriolisStrength { get; set; }

                public float CoriolisParameter { get; set; }
                public float AmbientRelativeHumidity { get; set; }

        public float EnableTemporalPatches { get; set; }
        public int PatchSubstepTicks { get; set; }
        public int PatchActivationIntervalTicks { get; set; }
        public int PatchSeedFootprintSize { get; set; }
        public int PatchCouplingWidth { get; set; }
        public int PatchStencilHaloWidth { get; set; }
        public int PatchRetirementCoarseCycles { get; set; }
        public float PatchGlobalFallbackFraction { get; set; }
        public float PatchCflLimitCells { get; set; }
        public float PatchSafeDivergence { get; set; }
        public float PatchSafeTemperatureStep { get; set; }
        public float PatchSafeVelocityImpulse { get; set; }
        public float PatchScalarBoundaryRelaxation { get; set; }

        public LocalAtmosphereSettings Clone()
        {
            LocalAtmosphereSettings clone = new LocalAtmosphereSettings();
            clone.CopyFrom(this);
            return clone;
        }

        public void CopyFrom(LocalAtmosphereSettings source)
        {
            if (source == null)
            {
                source = Default;
            }

            TimeStep = source.TimeStep;
            PressureIterations = source.PressureIterations;
            PressureAccelerationScale = source.PressureAccelerationScale;
            VelocityDiffusion = source.VelocityDiffusion;
            VelocityDamping = source.VelocityDamping;
            AmbientWindNudgeFraction = source.AmbientWindNudgeFraction;
            TemperatureDiffusion = source.TemperatureDiffusion;
            MoistureDiffusion = source.MoistureDiffusion;
            GasDiffusion = source.GasDiffusion;
            GasDiffusionIterations = source.GasDiffusionIterations;
            OxygenPercent = source.OxygenPercent;
            OutdoorOxygenRelaxation = source.OutdoorOxygenRelaxation;
            ScalarDiffusionIterations = source.ScalarDiffusionIterations;
            OutdoorHumidityRelaxation = source.OutdoorHumidityRelaxation;
            VaporCapacityBase = source.VaporCapacityBase;
            EvaporationRate = source.EvaporationRate;
            MistEvaporationRate = source.MistEvaporationRate;
            WindEvaporationStrength = source.WindEvaporationStrength;
            MinimumEvaporationPressurePascals = source.MinimumEvaporationPressurePascals;
            MaxPressureEvaporationFactor = source.MaxPressureEvaporationFactor;
            CondensationRate = source.CondensationRate;
            LatentHeatPerUnit = source.LatentHeatPerUnit;
            MaxLatentHeatTemperatureDeltaCelsius = source.MaxLatentHeatTemperatureDeltaCelsius;
            ConfinedThermalPressureGain = source.ConfinedThermalPressureGain;
            UnroofedThermalPressureLoss = source.UnroofedThermalPressureLoss;
            AmbientTemperatureCelsius = source.AmbientTemperatureCelsius;
            AmbientWindSpeed = source.AmbientWindSpeed;
            AmbientWindNorthSpeed = source.AmbientWindNorthSpeed;
            MaxWindSpeed = source.MaxWindSpeed;
            MaxMistDensity = source.MaxMistDensity;
            OutdoorMistDissipation = source.OutdoorMistDissipation;
            MaxHumidityModelTemperatureCelsius = source.MaxHumidityModelTemperatureCelsius;
            OpenBoundaryBandWidth = source.OpenBoundaryBandWidth;
            BoundaryPressureRelaxation = source.BoundaryPressureRelaxation;
            BoundaryVelocityRelaxation = source.BoundaryVelocityRelaxation;
            MinimumTemperatureCelsius = source.MinimumTemperatureCelsius;
            MinimumVaporCapacity = source.MinimumVaporCapacity;
            MagnusTetensNumerator = source.MagnusTetensNumerator;
            MagnusTetensDenominatorOffset = source.MagnusTetensDenominatorOffset;
            NonRainAmbientHumidityScale = source.NonRainAmbientHumidityScale;
            OutdoorTemperatureRelaxation = source.OutdoorTemperatureRelaxation;
            ThermalPressureTemperatureThreshold = source.ThermalPressureTemperatureThreshold;
            MistPawnEffectIntervalTicks = source.MistPawnEffectIntervalTicks;
            DenseMistThoughtThresholdRatio = source.DenseMistThoughtThresholdRatio;
            MistVisibilityThresholdRatio = source.MistVisibilityThresholdRatio;
            MinimumMistVisibilityFactor = source.MinimumMistVisibilityFactor;
            MistCondensationSupersaturationRatio = source.MistCondensationSupersaturationRatio;
            MistEvaporationHumidityRatio = source.MistEvaporationHumidityRatio;
            MistMinimumPhaseChange = source.MistMinimumPhaseChange;
            MistNumericalFloor = source.MistNumericalFloor;
            MistRenderZeroDensity = source.MistRenderZeroDensity;
            MistRenderFullDensity = source.MistRenderFullDensity;
            MistGameplayReleaseRatio = source.MistGameplayReleaseRatio;
            BlindSmokeDissipationPerTick = source.BlindSmokeDissipationPerTick;
            ToxGasDissipationPerTick = source.ToxGasDissipationPerTick;
            RotStinkDissipationPerTick = source.RotStinkDissipationPerTick;
            DeadlifeDustDissipationPerTick = source.DeadlifeDustDissipationPerTick;
            VacuumGasDissipationPerTickFactor = source.VacuumGasDissipationPerTickFactor;
            RainHumidityThreshold = source.RainHumidityThreshold;
            HeatEqualizationMultiplier = source.HeatEqualizationMultiplier;
            WindDamageEnabled = source.WindDamageEnabled;
            WindDamageCheckIntervalTicks = source.WindDamageCheckIntervalTicks;
            WindDamageBaseSpeed = source.WindDamageBaseSpeed;
            WindDamageSpeedPerHitPoint = source.WindDamageSpeedPerHitPoint;
            WindDamageRatePerHour = source.WindDamageRatePerHour;
            WindDamageChunkMin = source.WindDamageChunkMin;
            WindDamageChunkMax = source.WindDamageChunkMax;
            WindDamageGlancingFactor = source.WindDamageGlancingFactor;
            WindDamageGustFactor = source.WindDamageGustFactor;
            WindDamageShareBeta = source.WindDamageShareBeta;
            WindDamageCapacityExponent = source.WindDamageCapacityExponent;
            WindDamageMinCapacity = source.WindDamageMinCapacity;
            WindDamageDoorShare = source.WindDamageDoorShare;
            WindDamageStormStartSweeps = source.WindDamageStormStartSweeps;
            WindDamageMaxEventsPerCheck = source.WindDamageMaxEventsPerCheck;
            WindDamageRefundFraction = source.WindDamageRefundFraction;
            WindDamagePassablesEnabled = source.WindDamagePassablesEnabled;
            WindDamagePassableBaseSpeed = source.WindDamagePassableBaseSpeed;
            WindDamagePassableSpeedPerHitPoint = source.WindDamagePassableSpeedPerHitPoint;
            WindDamageMinFillPercent = source.WindDamageMinFillPercent;
            WindDamageOpenDoorFill = source.WindDamageOpenDoorFill;
            WindDamageGustLoad = source.WindDamageGustLoad;
            WindDamageDragCoefficient = source.WindDamageDragCoefficient;
            WindDamageFriction = source.WindDamageFriction;
            WindDamageAnchorLight = source.WindDamageAnchorLight;
            WindDamageAnchorMedium = source.WindDamageAnchorMedium;
            WindDamageAnchorHeavy = source.WindDamageAnchorHeavy;
            WindDamageTumbleDamageMin = source.WindDamageTumbleDamageMin;
            WindDamageTumbleDamageMax = source.WindDamageTumbleDamageMax;
            WindDamageSalvageChance = source.WindDamageSalvageChance;
            WindDamageSalvageHitPointFraction = source.WindDamageSalvageHitPointFraction;
            WindDamageUprootChance = source.WindDamageUprootChance;
            WindDamageUprootRainMultiplier = source.WindDamageUprootRainMultiplier;
            WindDamageFallenTimberFraction = source.WindDamageFallenTimberFraction;
            WindDamageCarryCellsPerSpeed = source.WindDamageCarryCellsPerSpeed;
            WindDamagePlantListStormSpeed = source.WindDamagePlantListStormSpeed;
            WindDamagePlantExposureFactor = source.WindDamagePlantExposureFactor;
            WindDamageWildPlantExposure = source.WindDamageWildPlantExposure;
            WindDamageMaxWildEventsPerCheck = source.WindDamageMaxWildEventsPerCheck;
            WindDamageRoofsEnabled = source.WindDamageRoofsEnabled;
            WindDamageRoofRatingSpeed = source.WindDamageRoofRatingSpeed;
            WindDamageRoofUnderCoefficient = source.WindDamageRoofUnderCoefficient;
            WindDamageRoofEdgeCoefficient = source.WindDamageRoofEdgeCoefficient;
            WindDamageRoofMinSupport = source.WindDamageRoofMinSupport;
            WindDamageRoofDeadLoadPa = source.WindDamageRoofDeadLoadPa;
            WindDamageRoofRatePerHour = source.WindDamageRoofRatePerHour;
            WindDamageRoofPressureScale = source.WindDamageRoofPressureScale;
            WindDamageMaxRoofEventsPerCheck = source.WindDamageMaxRoofEventsPerCheck;
            WindDamageRoofDebrisCarryCells = source.WindDamageRoofDebrisCarryCells;
            WindDamageRoofEffectTicks = source.WindDamageRoofEffectTicks;
            WindDamageMaxRoofEffectsPerCheck = source.WindDamageMaxRoofEffectsPerCheck;
            WindDamageRoofCornerCoefficient = source.WindDamageRoofCornerCoefficient;
            WindDamageRoofGustFactor = source.WindDamageRoofGustFactor;
            PlantSwayEnabled = source.PlantSwayEnabled;
            PlantSwayUpdateIntervalTicks = source.PlantSwayUpdateIntervalTicks;
            PlantSwayDirtyStepSeconds = source.PlantSwayDirtyStepSeconds;
            PlantSwaySectionsPerStep = source.PlantSwaySectionsPerStep;
            PlantSwayReferenceSpeed = source.PlantSwayReferenceSpeed;
            PlantSwayLevel1Speed = source.PlantSwayLevel1Speed;
            PlantSwayLevel2Speed = source.PlantSwayLevel2Speed;
            PlantSwayLevel3Speed = source.PlantSwayLevel3Speed;
            PlantSwayHysteresis = source.PlantSwayHysteresis;
            PlantSwayMinHoldTicks = source.PlantSwayMinHoldTicks;
            PlantSwayAmplitudeCalm = source.PlantSwayAmplitudeCalm;
            PlantSwayAmplitudeBreeze = source.PlantSwayAmplitudeBreeze;
            PlantSwayAmplitudeStrong = source.PlantSwayAmplitudeStrong;
            PlantSwayAmplitudeStorm = source.PlantSwayAmplitudeStorm;
            PlantSwayLeanBreeze = source.PlantSwayLeanBreeze;
            PlantSwayLeanStrong = source.PlantSwayLeanStrong;
            PlantSwayLeanStorm = source.PlantSwayLeanStorm;
            PlantSwayLeanZShare = source.PlantSwayLeanZShare;
            PlantSwayPhaseFloor = source.PlantSwayPhaseFloor;
            PlantSwayShaderEnabled = source.PlantSwayShaderEnabled;
            PlantSwayShaderLeanScale = source.PlantSwayShaderLeanScale;
            PlantSwayShaderGustCells = source.PlantSwayShaderGustCells;
            PlantSwayShaderGustFrequency = source.PlantSwayShaderGustFrequency;
            PlantSwayPhaseStorm = source.PlantSwayPhaseStorm;
            PlantSwayShaderAlign = source.PlantSwayShaderAlign;
            PlantSwayShaderGustSpeed = source.PlantSwayShaderGustSpeed;
            PlantSwayShaderWindCells = source.PlantSwayShaderWindCells;
            PlantSwayExtremeSpeed = source.PlantSwayExtremeSpeed;
            PlantSwayLeanExtreme = source.PlantSwayLeanExtreme;
            PlantSwayShaderGustExtreme = source.PlantSwayShaderGustExtreme;
            PlantSwayResponseTicks = source.PlantSwayResponseTicks;
            WindTransportPawnStaggerSpeed = source.WindTransportPawnStaggerSpeed;
            WindTransportPawnKnockdownSpeed = source.WindTransportPawnKnockdownSpeed;
            WindTransportPawnThrowSpeed = source.WindTransportPawnThrowSpeed;
            WindTransportPawnMaxDistance = source.WindTransportPawnMaxDistance;
            WindTransportPawnJoulesPerHp = source.WindTransportPawnJoulesPerHp;
            WindTransportMaxThrowsPerCheck = source.WindTransportMaxThrowsPerCheck;
            WindTransportStaggerTicks = source.WindTransportStaggerTicks;
            WindTransportStunMinTicks = source.WindTransportStunMinTicks;
            WindTransportStunMaxTicks = source.WindTransportStunMaxTicks;
            WindTransportLieMinTicks = source.WindTransportLieMinTicks;
            WindTransportLieMaxTicks = source.WindTransportLieMaxTicks;
            WindTransportReturnMinHours = source.WindTransportReturnMinHours;
            WindTransportReturnMaxHours = source.WindTransportReturnMaxHours;
            WindTransportReturnChance = source.WindTransportReturnChance;
            WindWalkEnabled = source.WindWalkEnabled;
            WindWalkHeadwindLoss = source.WindWalkHeadwindLoss;
            WindWalkTailwindGain = source.WindWalkTailwindGain;
            WindWalkCrosswindLoss = source.WindWalkCrosswindLoss;
            WindWalkMinFactor = source.WindWalkMinFactor;
            WindWalkMaxFactor = source.WindWalkMaxFactor;
            WindWalkCalmSpeed = source.WindWalkCalmSpeed;
            WindWalkFlyerAirspeed = source.WindWalkFlyerAirspeed;
            WindWalkFlyerMinFactor = source.WindWalkFlyerMinFactor;
            WindWalkFlyerMaxFactor = source.WindWalkFlyerMaxFactor;
            WindTransportFlyerFlipFactor = source.WindTransportFlyerFlipFactor;
            WindTransportCoverCatchChance = source.WindTransportCoverCatchChance;
            JetInletSpreadCells = source.JetInletSpreadCells;
            CompressiblePressure = source.CompressiblePressure;
            CompressibleSkyCoupling = source.CompressibleSkyCoupling;
            CompressibleAdiabaticFactor = source.CompressibleAdiabaticFactor;
            CompressibleSolver = source.CompressibleSolver;
            CompressibleSorOmega = source.CompressibleSorOmega;
            CompressibleSorOmegaScale = source.CompressibleSorOmegaScale;
            CompressibleAdaptive = source.CompressibleAdaptive;
            CompressibleMinSweeps = source.CompressibleMinSweeps;
            CompressibleMaxSweeps = source.CompressibleMaxSweeps;
            CompressibleSolveTolerance = source.CompressibleSolveTolerance;
            WindDamageWallPressureScale = source.WindDamageWallPressureScale;
            WindTransportJetIngestPawnDamage = source.WindTransportJetIngestPawnDamage;
            WindTransportJetIngestItemDamage = source.WindTransportJetIngestItemDamage;
            WindTransportJetIngestJetDamagePawn = source.WindTransportJetIngestJetDamagePawn;
            WindTransportJetIngestJetDamageItemBase = source.WindTransportJetIngestJetDamageItemBase;
            WindTransportJetIngestJetDamagePerKg = source.WindTransportJetIngestJetDamagePerKg;
            WindTransportJetIngestJetDamageItemMax = source.WindTransportJetIngestJetDamageItemMax;
            WindTransportJetIngestBreakdownChance = source.WindTransportJetIngestBreakdownChance;
            WindRouteEnabled = source.WindRouteEnabled;
            WindRouteMaxOffset = source.WindRouteMaxOffset;
            WindRouteRefreshTicks = source.WindRouteRefreshTicks;
            WindRouteMoveTicks = source.WindRouteMoveTicks;
            WindRouteDestinationGrids = source.WindRouteDestinationGrids;
            WindRouteDestinationMinDistance = source.WindRouteDestinationMinDistance;
            WindRouteDestinationCache = source.WindRouteDestinationCache;
            WindRouteDestinationBlock = source.WindRouteDestinationBlock;
            WindRouteMaxBuildsPerTick = source.WindRouteMaxBuildsPerTick;
            WindTransportEnabled = source.WindTransportEnabled;
            WindTransportGustFactor = source.WindTransportGustFactor;
            WindTransportFriction = source.WindTransportFriction;
            WindTransportDragCoefficient = source.WindTransportDragCoefficient;
            WindTransportRatePerHour = source.WindTransportRatePerHour;
            WindTransportRateCap = source.WindTransportRateCap;
            WindTransportFlightTimeMax = source.WindTransportFlightTimeMax;
            WindTransportMaxDistance = source.WindTransportMaxDistance;
            WindTransportStorageFactor = source.WindTransportStorageFactor;
            WindTransportCorpseSpeed = source.WindTransportCorpseSpeed;
            WindTransportLyingFactor = source.WindTransportLyingFactor;
            WindTransportDensityTextile = source.WindTransportDensityTextile;
            WindTransportDensityCrate = source.WindTransportDensityCrate;
            WindTransportDensityPlant = source.WindTransportDensityPlant;
            WindTransportDensityFood = source.WindTransportDensityFood;
            WindTransportDensityLight = source.WindTransportDensityLight;
            WindTransportDensityManufactured = source.WindTransportDensityManufactured;
            WindTransportDensityStone = source.WindTransportDensityStone;
            WindTransportDensityMetal = source.WindTransportDensityMetal;
            WindTransportDensityPrecious = source.WindTransportDensityPrecious;
            WindTransportWallJoulesPerHp = source.WindTransportWallJoulesPerHp;
            WindTransportItemJoulesPerHp = source.WindTransportItemJoulesPerHp;
            WindTransportItemImpactMaxFraction = source.WindTransportItemImpactMaxFraction;
            WindTransportItemLandingMaxFraction = source.WindTransportItemLandingMaxFraction;
            WindTransportRockFactor = source.WindTransportRockFactor;
            WindTransportDebrisJoulesPerHp = source.WindTransportDebrisJoulesPerHp;
            WindTransportDebrisMaxDamage = source.WindTransportDebrisMaxDamage;
            WindTransportDebrisHitChance = source.WindTransportDebrisHitChance;
            WindTransportCoverHeightPerFill = source.WindTransportCoverHeightPerFill;
            WindTransportTreeHeight = source.WindTransportTreeHeight;
            WindTransportTreeCatchChance = source.WindTransportTreeCatchChance;
            WindTransportMaxLaunchesPerCheck = source.WindTransportMaxLaunchesPerCheck;
            WindTransportMaxFlyers = source.WindTransportMaxFlyers;
            WindTransportSpinDegPerSec = source.WindTransportSpinDegPerSec;
            WindTransportLostHalfLifeDays = source.WindTransportLostHalfLifeDays;
            WindTransportLostFindChance = source.WindTransportLostFindChance;
            ExplosionReferenceTntKg = source.ExplosionReferenceTntKg;
            ExplosionEffectRadiusFactor = source.ExplosionEffectRadiusFactor;
            ExplosionAirMassFactor = source.ExplosionAirMassFactor;
            ExplosionDamageExponent = source.ExplosionDamageExponent;
            ExplosionHeatDamageExponent = source.ExplosionHeatDamageExponent;
            ExplosionCoreRadiusRatio = source.ExplosionCoreRadiusRatio;
            ExplosionMinCoreRadius = source.ExplosionMinCoreRadius;
            ExplosionMaxCoreRadius = source.ExplosionMaxCoreRadius;
            ExplosionMaxOverpressureKPa = source.ExplosionMaxOverpressureKPa;
            ExplosionMaxRarefactionKPa = source.ExplosionMaxRarefactionKPa;
            ExplosionMaxWindSpeed = source.ExplosionMaxWindSpeed;
            ExplosionAcousticCourant = source.ExplosionAcousticCourant;
            ExplosionAcousticDamping = source.ExplosionAcousticDamping;
            ExplosionUnroofedAcousticDecayPerTick = source.ExplosionUnroofedAcousticDecayPerTick;
            ExplosionAcousticPressureCutoffKPa = source.ExplosionAcousticPressureCutoffKPa;
            ExplosionAcousticLifetimeTicks = source.ExplosionAcousticLifetimeTicks;
            ExplosionAcousticWindGain = source.ExplosionAcousticWindGain;
            ExplosionAcousticHandoffDelayTicks = source.ExplosionAcousticHandoffDelayTicks;
            ExplosionAcousticHandoffRatePerTick = source.ExplosionAcousticHandoffRatePerTick;
            ExplosionPressureResidueDiffusion = source.ExplosionPressureResidueDiffusion;
            ExplosionPressureResidueDamping = source.ExplosionPressureResidueDamping;
            ExplosionUnroofedResidueDecay = source.ExplosionUnroofedResidueDecay;
            ExplosionPressureResidueWindResponse = source.ExplosionPressureResidueWindResponse;
            ExplosionResidualWindFraction = source.ExplosionResidualWindFraction;
            ExplosionAirColumnHeight = source.ExplosionAirColumnHeight;
            ExplosionHeatFractionPerVanillaUnit = source.ExplosionHeatFractionPerVanillaUnit;
            ExplosionMaxTemperatureDelta = source.ExplosionMaxTemperatureDelta;
            EnableGroundHeating = source.EnableGroundHeating;
            MaxSolarPower = source.MaxSolarPower;
            GroundRadiativeRate = source.GroundRadiativeRate;
            GroundOutdoorCouplingRate = source.GroundOutdoorCouplingRate;
            GroundSkyRadiativeTemperatureCelsius = source.GroundSkyRadiativeTemperatureCelsius;
            GroundSkinAnchor = source.GroundSkinAnchor;
            GroundSkinAnchorRate = source.GroundSkinAnchorRate;
            GroundAnchorReferenceAlbedo = source.GroundAnchorReferenceAlbedo;
            GroundSkinExcessCelsius = source.GroundSkinExcessCelsius;
            GroundSkinExcessValid = source.GroundSkinExcessValid;
            GroundAirConductionRate = source.GroundAirConductionRate;
            RoofedFloorExchangePerTick = source.RoofedFloorExchangePerTick;
            RoofedFloorSoilAnchorPerTick = source.RoofedFloorSoilAnchorPerTick;
            SubsurfaceSoilTemperatureCelsius = source.SubsurfaceSoilTemperatureCelsius;
            SubsurfaceSoilAnchorValid = source.SubsurfaceSoilAnchorValid;
            FloorHeatCapacityRatio = source.FloorHeatCapacityRatio;
            RoofAirHeatingRate = source.RoofAirHeatingRate;
            RoofAirCouplingRate = source.RoofAirCouplingRate;
            MinLatitudeFactor = source.MinLatitudeFactor;
            CoriolisStrength = source.CoriolisStrength;
            EnableTemporalPatches = source.EnableTemporalPatches;
            PatchSubstepTicks = source.PatchSubstepTicks;
            PatchActivationIntervalTicks = source.PatchActivationIntervalTicks;
            PatchSeedFootprintSize = source.PatchSeedFootprintSize;
            PatchCouplingWidth = source.PatchCouplingWidth;
            PatchStencilHaloWidth = source.PatchStencilHaloWidth;
            PatchRetirementCoarseCycles = source.PatchRetirementCoarseCycles;
            PatchGlobalFallbackFraction = source.PatchGlobalFallbackFraction;
            PatchCflLimitCells = source.PatchCflLimitCells;
            PatchSafeDivergence = source.PatchSafeDivergence;
            PatchSafeTemperatureStep = source.PatchSafeTemperatureStep;
            PatchSafeVelocityImpulse = source.PatchSafeVelocityImpulse;
            PatchScalarBoundaryRelaxation = source.PatchScalarBoundaryRelaxation;

        }
    }
}
