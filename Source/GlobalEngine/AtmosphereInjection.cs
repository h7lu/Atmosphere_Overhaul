namespace AtmosphereOverhaul.Simulation.Global.V2
{

    public sealed partial class AutodriveSession
    {

        internal void RebaseClockForInjection(int originFrameTick, double calendarSecondsAtOrigin)
        {
            if (disposed || targetHour != 0) throw new InvalidOperationException("Rebase the clock only at a completed hour.");
            Core.State.ElapsedSeconds = 3600;
            OriginGameTick = originFrameTick;
            double offset = calendarSecondsAtOrigin % CalendarYearSeconds;
            Core.SurfaceCalendarOffsetSeconds = offset < 0 ? offset + CalendarYearSeconds : offset;
            LegacyClock = false;
            Core.Cyclones.SyncClock();
        }

        internal void AdaptToWorld(float[] oldElevation, AutodriveSurface newSurface)
        {
            if (disposed || targetHour != 0) throw new InvalidOperationException("Adapt only at a completed model hour.");
            Core.DiscardSeaIceState();
            Core.Cyclones.Storms.Clear(); Core.Cyclones.Finished.Clear();
            Core.ConfigureSurface(newSurface, false);
            Core.RebaseToTerrain(oldElevation);
            Core.ResetSurfaceToGeography();
            Core.Moisture.ResetLedgers();
            Core.AutodriveInventory(out double mean, out double ke, out double mass);
            MeanTemperatureK = mean; KineticEnergyJ = ke;
            initialEnergy = DiluteEnergy(); initialKe = lastHourKe = ke; initialMass = mass;
            PhysicalDefectJ = HourDynamicsDefectJ = 0;
            cumulative = default; terrainBaselineEstablished = true;
            keHistoryCount = keHistoryIndex = 0; Array.Clear(keHistory, 0, KeHistoryHours);
            Supervisor.ResetForThermalProfileMigration();
            Supervisor.RestartAnnualEnergyReference();
            cachedView = null;
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {

        internal void DiscardSeaIceState() { pendingSeaIce = null; SeaIceFraction = null; }

        internal void RebaseToTerrain(float[] oldElevation)
        {
            int n = Mesh.CellCount;
            var oldPressure = (float[])State.SurfacePressurePascals.Clone();
            for (int c = 0; c < n; c++)
            {
                double dz = SurfaceElevationMeters[c] - oldElevation[c];
                if (dz == 0) continue;
                double t = Math.Max(200, Math.Min(320, LayerTemperatureKelvin[7 * n + c]));
                double oldPs = oldPressure[c];
                double newPs = oldPs * Math.Exp(-GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared * dz / (GlobalAtmosphereV2Constants.GasConstantDryAir * t));
                State.SurfacePressurePascals[c] = (float)Math.Max(GlobalAtmosphereV2Constants.ModelTopPressurePascals + 1000, Math.Min(105000, newPs));
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    int i = layer * n + c;
                    double before = VerticalCoordinate.LayerCenterPressurePascals(layer, (float)oldPs);
                    double after = VerticalCoordinate.LayerCenterPressurePascals(layer, State.SurfacePressurePascals[c]);
                    State.PotentialTemperatureKelvin[i] += (float)(AutodriveThermalProfile.PotentialTemperature(after, Mesh.CellCenterY[c])
                        - AutodriveThermalProfile.PotentialTemperature(before, Mesh.CellCenterY[c]));
                }
            }
            Moisture.RebaseForTerrain(oldPressure);
            ReconstructHydrostaticState();
        }

        internal void ResetSurfaceToGeography()
        {
            int n = Mesh.CellCount;
            for (int c = 0; c < n; c++)
            {
                double target = MosaicStatic(4, c), seaTarget = MosaicStatic(9, c), share = MosaicStatic(11, c);
                Moisture.SurfaceLandTemperature[c] = Moisture.SurfaceDeepTemperature[c] = target;
                Moisture.SurfaceSeaTemperature[c] = Math.Max(seaTarget, FreezingK);
                Moisture.SurfaceSeaDeepTemperature[c] = Math.Max(seaTarget, FreezingK);
                Moisture.SurfaceIceTemperature[c] = Math.Min(seaTarget, FreezingK);
                MixSurfaceTemperature(c);
            }
            RefreshEffectiveSurface();
        }
    }

    internal sealed partial class MoistPhysics
    {

        internal void ResetLedgers()
        {
            Evaporated = Precipitated = Condensed = Reevaporated = LatentDryWorkJ = PhaseResidualJ = 0;
            InitialWater = Sum(Vapor) + Sum(Cloud);
        }
    }
}
