using System;

namespace AtmosphereOverhaul.Simulation.Patches
{
        public sealed class TemporalPatchSnapshot
    {
        public TemporalPatchSnapshot(int simulationTick, TemporalPatchTopology topology,
            float[] velocityX, float[] velocityZ, float[] pressure, float[] temperature,
            float[] moisture, float[] mist, float[] relativeHumidity, float[] oxygen,
            float[] groundTemperature)
        {
            SimulationTick = simulationTick;
            Topology = topology;
            VelocityX = velocityX;
            VelocityZ = velocityZ;
            Pressure = pressure;
            Temperature = temperature;
            Moisture = moisture;
            Mist = mist;
            RelativeHumidity = relativeHumidity;
            Oxygen = oxygen;
            GroundTemperature = groundTemperature;
        }

        public int SimulationTick { get; private set; }
        public TemporalPatchTopology Topology { get; private set; }
        public float[] VelocityX { get; private set; }
        public float[] VelocityZ { get; private set; }
        public float[] Pressure { get; private set; }
        public float[] Temperature { get; private set; }
        public float[] Moisture { get; private set; }
        public float[] Mist { get; private set; }
        public float[] RelativeHumidity { get; private set; }
        public float[] Oxygen { get; private set; }
        public float[] GroundTemperature { get; private set; }

        public bool TryBlendSample(int mapIndex, ref LocalAtmosphereSample sample)
        {
            int slot;
            if (Topology == null || !Topology.TryGetSlot(mapIndex, out slot)) return false;
            float weight = Topology.CoreWeight[mapIndex];
            if (weight <= 0f) return false;
            sample.VelocityX += (VelocityX[slot] - sample.VelocityX) * weight;
            sample.VelocityZ += (VelocityZ[slot] - sample.VelocityZ) * weight;
            sample.Pressure += (Pressure[slot] - sample.Pressure) * weight;
            sample.Temperature += (Temperature[slot] - sample.Temperature) * weight;
            sample.Moisture += (RelativeHumidity[slot] - sample.Moisture) * weight;
            float oxygen = sample.OxygenPercent + (Oxygen[slot] - sample.OxygenPercent) * weight;
            sample.OxygenPercent = (byte)Math.Max(0, Math.Min(100, (int)Math.Round(oxygen)));
            return true;
        }
    }
}
