using System;
using System.Collections.Generic;
using Verse;

namespace AtmosphereOverhaul.Simulation.Global
{
    public struct GlobalAtmosphereCellEffect
    {
        public float AtmosphericHeatWattsPerSquareMeter;
        public float SurfaceHeatWattsPerSquareMeter;
        public bool OverrideSunlightTransmission;
        public float SunlightTransmission;
        public int TracerId;
        public double TracerEmissionKilogramsPerSecond;
        public double DurationSimulationSeconds;

        public float ColumnHeatingKelvinPerHour;
        public bool UseThermostat;
        public float ThermostatTargetCelsius;

        public bool ThermostatRelativeToVanilla;
        public float RadiusRadians;

        public static GlobalAtmosphereCellEffect Heater(float kelvinPerHour, float targetCelsius)
            => new GlobalAtmosphereCellEffect { ColumnHeatingKelvinPerHour = kelvinPerHour, UseThermostat = true, ThermostatTargetCelsius = targetCelsius };

        public static GlobalAtmosphereCellEffect ClimateShift(float kelvinPerHour, float offsetFromVanilla, float radiusRadians)
            => new GlobalAtmosphereCellEffect { ColumnHeatingKelvinPerHour = kelvinPerHour, UseThermostat = true, ThermostatTargetCelsius = offsetFromVanilla,
                ThermostatRelativeToVanilla = true, RadiusRadians = radiusRadians };

        public static GlobalAtmosphereCellEffect AreaShade(float transmission, float radiusRadians)
            => new GlobalAtmosphereCellEffect { OverrideSunlightTransmission = true, SunlightTransmission = transmission, RadiusRadians = radiusRadians };
    }

    public struct GlobalAtmosphereCellInputReceipt
    {
        public long CommandId;
        public long Revision;
        public double EffectiveSimulationSeconds;
    }

    internal sealed class GlobalAtmosphereCellInputCommand : IExposable
    {
        public long CommandId, Revision;
        public string Handle;
        public int TileId, TracerId;
        public float AtmosphericHeat, SurfaceHeat, Sunlight = 1f;
        public double Emission, Duration, EffectiveSeconds = -1;
        public float HeatingKPerHour, ThermostatTarget = float.NaN;
        public bool Remove;

        public int EffectiveFrameTick = -1;
        public bool RelativeTarget;
        public float RadiusRadians;

        public void ExposeData()
        {
            Scribe_Values.Look(ref CommandId, "id"); Scribe_Values.Look(ref Revision, "revision");
            Scribe_Values.Look(ref Handle, "handle"); Scribe_Values.Look(ref TileId, "tile");
            Scribe_Values.Look(ref TracerId, "tracer"); Scribe_Values.Look(ref AtmosphericHeat, "airHeat");
            Scribe_Values.Look(ref SurfaceHeat, "surfaceHeat"); Scribe_Values.Look(ref Sunlight, "sunlight", 1f);
            Scribe_Values.Look(ref Emission, "emission"); Scribe_Values.Look(ref Duration, "duration");
            Scribe_Values.Look(ref EffectiveSeconds, "effective", -1); Scribe_Values.Look(ref Remove, "remove");
            Scribe_Values.Look(ref HeatingKPerHour, "heatingKPerHour"); Scribe_Values.Look(ref ThermostatTarget, "thermostat", float.NaN);
            Scribe_Values.Look(ref EffectiveFrameTick, "effectiveTick", -1); Scribe_Values.Look(ref RelativeTarget, "relativeTarget");
            Scribe_Values.Look(ref RadiusRadians, "radius");
        }
    }

    internal sealed class GlobalCycloneSeedCommand : IExposable
    {
        public long Id;
        public float LatitudeDegrees, LongitudeDegrees, MaximumWindMps;
        public int EffectiveFrameTick = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Id, "id"); Scribe_Values.Look(ref LatitudeDegrees, "lat"); Scribe_Values.Look(ref LongitudeDegrees, "lon");
            Scribe_Values.Look(ref MaximumWindMps, "vmax"); Scribe_Values.Look(ref EffectiveFrameTick, "effectiveTick", -1);
        }
    }

    internal sealed class GlobalAtmosphereCellInputHour
    {
        internal long Version;
        internal readonly List<GlobalAtmosphereCellInputCommand> Active = new List<GlobalAtmosphereCellInputCommand>();
        internal readonly List<float> Fractions = new List<float>();
    }

    internal sealed class GlobalAtmosphereCellInputRegistry : IExposable
    {
        private List<GlobalAtmosphereCellInputCommand> commands = new List<GlobalAtmosphereCellInputCommand>();
        private List<float> tracerExtinction = new List<float> { 0, 0, 0, 0 };
        private long nextCommandId, version;
        private readonly object gate = new object();

        internal GlobalAtmosphereCellInputReceipt Set(string handle, int tileId, long revision, GlobalAtmosphereCellEffect effect, int effectiveFrameTick = -1)
        {
            if (string.IsNullOrWhiteSpace(handle)) throw new ArgumentException("A stable source handle is required.", nameof(handle));
            if (tileId < 0 || revision < 0 || !Finite(effect.AtmosphericHeatWattsPerSquareMeter)
                || !Finite(effect.SurfaceHeatWattsPerSquareMeter)
                || (effect.OverrideSunlightTransmission && (!Finite(effect.SunlightTransmission)
                    || effect.SunlightTransmission < 0 || effect.SunlightTransmission > 1))
                || effect.TracerId < 0 || effect.TracerId >= 4
                || !Finite(effect.TracerEmissionKilogramsPerSecond) || effect.TracerEmissionKilogramsPerSecond < 0
                || !Finite(effect.DurationSimulationSeconds) || effect.DurationSimulationSeconds < 0
                || !Finite(effect.ColumnHeatingKelvinPerHour) || Math.Abs(effect.ColumnHeatingKelvinPerHour) > 100
                || (effect.UseThermostat && !Finite(effect.ThermostatTargetCelsius))
                || !Finite(effect.RadiusRadians) || effect.RadiusRadians < 0 || effect.RadiusRadians > 1)
                throw new ArgumentOutOfRangeException(nameof(effect));
            lock (gate)
            {
                long latest = LatestRevision(handle);
                if (revision <= latest) return ReceiptFor(handle, latest);
                var command = new GlobalAtmosphereCellInputCommand
                {
                    CommandId = ++nextCommandId, Revision = revision, Handle = handle, TileId = tileId,
                    TracerId = effect.TracerId, AtmosphericHeat = effect.AtmosphericHeatWattsPerSquareMeter,
                    SurfaceHeat = effect.SurfaceHeatWattsPerSquareMeter,
                    Sunlight = effect.OverrideSunlightTransmission ? effect.SunlightTransmission : 1f,
                    Emission = effect.TracerEmissionKilogramsPerSecond, Duration = effect.DurationSimulationSeconds,
                    HeatingKPerHour = effect.ColumnHeatingKelvinPerHour,
                    ThermostatTarget = effect.UseThermostat ? effect.ThermostatTargetCelsius : float.NaN,
                    RelativeTarget = effect.UseThermostat && effect.ThermostatRelativeToVanilla, RadiusRadians = effect.RadiusRadians,
                    EffectiveFrameTick = effectiveFrameTick
                };
                commands.Add(command); version++;
                return ToReceipt(command);
            }
        }

        internal GlobalAtmosphereCellInputReceipt Remove(string handle, long revision, int effectiveFrameTick = -1)
        {
            if (string.IsNullOrWhiteSpace(handle) || revision < 0) throw new ArgumentException("Invalid source removal.");
            lock (gate)
            {
                long latest = LatestRevision(handle);
                if (revision <= latest) return ReceiptFor(handle, latest);
                var command = new GlobalAtmosphereCellInputCommand
                    { CommandId = ++nextCommandId, Revision = revision, Handle = handle, Remove = true, EffectiveFrameTick = effectiveFrameTick };
                commands.Add(command); version++;
                return ToReceipt(command);
            }
        }

        internal GlobalAtmosphereCellInputHour BeginHour(double simulationSeconds, int stateFrameTick)
        {
            lock (gate)
            {
                bool assigned = false;
                foreach (var command in commands) if (command.EffectiveSeconds < 0)
                {
                    if (command.EffectiveFrameTick < 0) command.EffectiveSeconds = simulationSeconds;
                    else if (stateFrameTick >= command.EffectiveFrameTick)
                        command.EffectiveSeconds = simulationSeconds
                            - (double)(stateFrameTick - command.EffectiveFrameTick) / GlobalClimateConstants.TicksPerHour * 3600;
                    else continue;
                    assigned = true;
                }
                if (assigned) version++;

                var latest = new Dictionary<string, GlobalAtmosphereCellInputCommand>();
                foreach (var command in commands)
                    if (command.EffectiveSeconds >= 0 && command.EffectiveSeconds <= simulationSeconds
                        && (!latest.TryGetValue(command.Handle, out var old) || command.Revision >= old.Revision))
                        latest[command.Handle] = command;
                Prune(latest, simulationSeconds);
                var result = new GlobalAtmosphereCellInputHour { Version = version };
                foreach (var command in latest.Values)
                {
                    if (command.Remove) continue;
                    double overlap = 3600;
                    if (command.Duration > 0)
                        overlap = Math.Max(0, Math.Min(simulationSeconds + 3600,
                            command.EffectiveSeconds + command.Duration) - Math.Max(simulationSeconds, command.EffectiveSeconds));
                    if (overlap <= 0) continue;
                    result.Active.Add(command); result.Fractions.Add((float)(overlap / 3600));
                }
                SortActive(result);
                return result;
            }
        }

        private const double PruneHorizonSeconds = 72 * 3600;
        private void Prune(Dictionary<string, GlobalAtmosphereCellInputCommand> latest, double simulationSeconds)
        {
            double horizon = simulationSeconds - PruneHorizonSeconds;
            commands.RemoveAll(c => c.EffectiveSeconds >= 0 && latest.TryGetValue(c.Handle, out var newest) && newest != c
                && newest.Revision > c.Revision && newest.EffectiveSeconds <= horizon);
        }

        internal GlobalAtmosphereCellInputReceipt SetAutomatic(string handle, int tileId, GlobalAtmosphereCellEffect effect, int effectiveFrameTick = -1)
        { lock (gate) return Set(handle, tileId, LatestRevision(handle) + 1, effect, effectiveFrameTick); }
        internal GlobalAtmosphereCellInputReceipt RemoveAutomatic(string handle, int effectiveFrameTick = -1)
        { lock (gate) return Remove(handle, LatestRevision(handle) + 1, effectiveFrameTick); }

        internal bool HeaterUnchanged(string handle, int tileId, float kelvinPerHour, float targetCelsius, float radiusRadians)
        {
            lock (gate)
                for (int i = commands.Count - 1; i >= 0; i--)
                {
                    var c = commands[i]; if (c.Handle != handle) continue;
                    if (c.Remove) return kelvinPerHour <= 0;
                    return c.TileId == tileId && c.HeatingKPerHour == kelvinPerHour && c.ThermostatTarget == targetCelsius && c.RadiusRadians == radiusRadians;
                }
            return kelvinPerHour <= 0;
        }

        internal List<string> HandlesWithPrefix(string prefix)
        {
            var result = new List<string>();
            lock (gate)
            {
                var latest = new Dictionary<string, GlobalAtmosphereCellInputCommand>();
                foreach (var c in commands) if (c.Handle.StartsWith(prefix, StringComparison.Ordinal)
                    && (!latest.TryGetValue(c.Handle, out var old) || c.Revision >= old.Revision)) latest[c.Handle] = c;
                foreach (var c in latest.Values) if (!c.Remove) result.Add(c.Handle);
            }
            return result;
        }

        internal float TracerExtinction(int tracerId) { lock (gate) return tracerId < tracerExtinction.Count ? tracerExtinction[tracerId] : 0; }

        private List<GlobalCycloneSeedCommand> cycloneSeeds = new List<GlobalCycloneSeedCommand>();

        internal long AddCycloneSeed(float latitudeDegrees, float longitudeDegrees, float maximumWindMps, int effectiveFrameTick)
        {
            lock (gate)
            {
                var seed = new GlobalCycloneSeedCommand { Id = ++nextCommandId, LatitudeDegrees = latitudeDegrees, LongitudeDegrees = longitudeDegrees,
                    MaximumWindMps = maximumWindMps, EffectiveFrameTick = effectiveFrameTick };
                cycloneSeeds.Add(seed); version++;
                return seed.Id;
            }
        }

        internal List<(float latitude, float longitude)> CycloneSeedSites()
        {
            var result = new List<(float, float)>();
            lock (gate) foreach (var seed in cycloneSeeds) result.Add((seed.LatitudeDegrees, seed.LongitudeDegrees));
            return result;
        }

        internal List<GlobalCycloneSeedCommand> CycloneSeedsAt(int stateFrameTick)
        {
            var result = new List<GlobalCycloneSeedCommand>();
            lock (gate)
                foreach (var seed in cycloneSeeds)
                {
                    if (seed.EffectiveFrameTick < 0) seed.EffectiveFrameTick = stateFrameTick;
                    if (seed.EffectiveFrameTick == stateFrameTick) result.Add(seed);
                }
            return result;
        }

        public void ExposeData()
        {
            lock (gate)
            {
                Scribe_Values.Look(ref nextCommandId, "nextCommandId"); Scribe_Values.Look(ref version, "version");
                Scribe_Collections.Look(ref commands, "commands", LookMode.Deep);
                Scribe_Collections.Look(ref tracerExtinction, "tracerExtinction", LookMode.Value);
                Scribe_Collections.Look(ref cycloneSeeds, "cycloneSeeds", LookMode.Deep);
                if (commands == null) commands = new List<GlobalAtmosphereCellInputCommand>();
                if (tracerExtinction == null) tracerExtinction = new List<float> { 0, 0, 0, 0 };
                if (cycloneSeeds == null) cycloneSeeds = new List<GlobalCycloneSeedCommand>();
            }
        }

        private long LatestRevision(string handle)
        { long value = -1; foreach (var c in commands) if (c.Handle == handle) value = Math.Max(value, c.Revision); return value; }
        private GlobalAtmosphereCellInputReceipt ReceiptFor(string handle, long revision)
        { for (int i = commands.Count - 1; i >= 0; i--) if (commands[i].Handle == handle && commands[i].Revision == revision) return ToReceipt(commands[i]); return default; }
        private static GlobalAtmosphereCellInputReceipt ToReceipt(GlobalAtmosphereCellInputCommand c)
            => new GlobalAtmosphereCellInputReceipt { CommandId = c.CommandId, Revision = c.Revision, EffectiveSimulationSeconds = c.EffectiveSeconds };
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static void SortActive(GlobalAtmosphereCellInputHour hour)
        {
            for (int i = 1; i < hour.Active.Count; i++)
            {
                var command = hour.Active[i]; float fraction = hour.Fractions[i]; int j = i - 1;
                while (j >= 0 && hour.Active[j].CommandId > command.CommandId)
                { hour.Active[j + 1] = hour.Active[j]; hour.Fractions[j + 1] = hour.Fractions[j]; j--; }
                hour.Active[j + 1] = command; hour.Fractions[j + 1] = fraction;
            }
        }
    }
}
