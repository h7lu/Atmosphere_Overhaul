
using System;
using System.Runtime.InteropServices;
using UnityEngine;
#if BURST_AOT
using Unity.Burst;
#endif
namespace AtmosphereOverhaul.Simulation.Burst
{

#if BURST_AOT
    [NoAlias]
#endif
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct BurstContext
    {
        public int Width;
        public int Height;
        public float* ObstacleMask;
        public float* obstacle;
        public float* roofMask;
        public float* groundT;
        public float* groundA;
        public float* groundK;
        public float* groundMin;
        public float* groundMax;
        public float* roofA;
        public float* roofK;
        public float* canopy;
        public float* airT;
        public float* transp;
        public float* tempDeltas;
        public float* moistureDeltas;
        public float sunPowerEffective;
        public bool doEvap;
        public float* GroundTemperature;
        public BurstSettings settings;
        public float* velocityX;
        public float* velocityZ;
        public float* source;
        public float* target;
        public float dt;
        public float* readBuffer;
        public float* writeBuffer;
        public float clampedDiffusion;
        public float* sourceX;
        public float* sourceZ;
        public float* targetX;
        public float* targetZ;
        public float ambientWindEast;
        public float ambientWindNorth;
        public float ambientNudgeFraction;
        public float* RoofMask;
        public byte* oxygenSource;
        public byte* oxygenTarget;
        public byte ambient;
        public float relaxation;
        public float* res;
        public float* resOut;
        public float rate;
        public float* FaceOpenX;
        public float* FaceOpenZ;
        public float* VelocityXRead;
        public float* VelocityZRead;
        public float* divergence;
        public float* externalDivergence;
        public float* PressureRead;
        public float* PressureWrite;
        public float acceleration;
        public float* VelocityXWrite;
        public float* VelocityZWrite;
        public float* fieldRead;
        public float* fieldWrite;
        public float* TemperatureRead;
        public float* MoistureRead;
        public float* MistRead;
        public float* RelativeHumidityRead;
        public float* localRainfall;
        public float* WaterMask;
        public float* vx;
        public float* vz;
        public float* mask;
        public float cosA;
        public float sinA;
        public float damping;
        public float* DampingMask;
        public float maxWindSpeed;
        public float maxWindSpeedSquared;
        public float* read;
        public float* write;
        public float* alpha;
        public float* beta;
        public float* pn;
        public float* rhs;
        public float* stored;
        public float alphaBase;
        public float sky;
        public float toSolver;
        public float h;
        public float* p;
        public float* omegaMap;
        public float* rowDelta;
        public int color;
        public float* rec;
        public void GroundEnergy(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (obstacle[i] <= 0f)
                {
                    continue;
                }

                bool isRoofed = roofMask[i] > 0.5f;

                AtmosphereGroundEnergyKernel.Result energy = AtmosphereGroundEnergyKernel.Advance(
                    groundT[i], airT[i], isRoofed, groundA[i], groundK[i],
                    groundMin[i], groundMax[i], roofA[i], roofK[i], canopy[i],
                    doEvap ? transp[i] : 0f, settings, sunPowerEffective);

                groundT[i] = energy.GroundTemperature;
                tempDeltas[i] += energy.AirTemperatureDelta;
                if (moistureDeltas != null) moistureDeltas[i] += energy.MoistureDelta;

            }
        }

        public void PassiveAdvection(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        target[index] = 0f;
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt, out float pastX, out float pastZ);
                    target[index] = BilinearSampleOpenAir(source, pastX, pastZ, source[index]);
                }

            }
        }

        public void PassiveDiffusion(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            writeBuffer[index] = readBuffer[index];
                            continue;
                        }

                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);
                        float current = readBuffer[index];
                        float weightedSum =
                            readBuffer[leftIndex] * ObstacleMask[leftIndex] +
                            readBuffer[rightIndex] * ObstacleMask[rightIndex] +
                            readBuffer[downIndex] * ObstacleMask[downIndex] +
                            readBuffer[upIndex] * ObstacleMask[upIndex];
                        float neighborWeight =
                            ObstacleMask[leftIndex] +
                            ObstacleMask[rightIndex] +
                            ObstacleMask[downIndex] +
                            ObstacleMask[upIndex];

                        if (neighborWeight <= 0f)
                        {
                            writeBuffer[index] = current;
                            continue;
                        }

                        float neighborAverage = weightedSum / neighborWeight;
                        writeBuffer[index] = current + (neighborAverage - current) * clampedDiffusion;
                    }

            }
        }

        public void VelocityAdvection(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    TraceBackwardUnbounded(x, z, sourceX[index], sourceZ[index], dt, out float pastX, out float pastZ);
                    float advX = SampleVelocityXWithOpenBoundary(sourceX, pastX, pastZ, ambientWindEast);
                    float advZ = SampleVelocityZWithOpenBoundary(sourceZ, pastX, pastZ);

                    if ((ambientWindEast != 0f || ambientWindNorth != 0f) && RoofMask[index] <= 0.5f)
                    {
                        advX += (ambientWindEast - advX) * ambientNudgeFraction;
                        advZ += (ambientWindNorth - advZ) * ambientNudgeFraction;
                    }
                    targetX[index] = advX * mask;
                    targetZ[index] = advZ * mask;
                }

            }
        }

        public void ScalarAdvection(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        target[index] = source[index];
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt, out float pastX, out float pastZ);
                    target[index] = BilinearSampleOpenAir(source, pastX, pastZ, source[index]);
                }

            }
        }

        public void OxygenAdvection(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        oxygenTarget[index] = ambient;
                        continue;
                    }

                    TraceBackward(x, z, velocityX[index], velocityZ[index], dt,
                        out float pastX, out float pastZ);
                    float value = BilinearSampleOxygen(oxygenSource, pastX, pastZ, oxygenSource[index]);
                    if (RoofMask[index] <= 0.5f && relaxation > 0f)
                    {
                        value += (ambient - value) * relaxation;
                        byte relaxed = QuantizeOxygen(value);

                        if (relaxed == oxygenSource[index] && relaxed != ambient)
                            relaxed = (byte)(relaxed < ambient ? relaxed + 1 : relaxed - 1);
                        oxygenTarget[index] = relaxed;
                    }
                    else oxygenTarget[index] = QuantizeOxygen(value);
                }

            }
        }

        public void OxygenDiffusion(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int i = Index(x, z);
                        if (ObstacleMask[i] <= 0f)
                        {
                            oxygenTarget[i] = oxygenSource[i];
                            resOut[i] = 0f;
                            continue;
                        }

                        float center = oxygenSource[i] + res[i];
                        float flux =
                            (oxygenSource[i + 1] + res[i + 1] - center) * FaceOpenX[i] +
                            (oxygenSource[i - 1] + res[i - 1] - center) * FaceOpenX[i - 1] +
                            (oxygenSource[i + Width] + res[i + Width] - center) * FaceOpenZ[i] +
                            (oxygenSource[i - Width] + res[i - Width] - center) * FaceOpenZ[i - Width];
                        float value = Mathf.Clamp(center + rate * flux, 0f, 100f);
                        byte whole = QuantizeOxygen(value);
                        oxygenTarget[i] = whole;
                        resOut[i] = value - whole;
                    }

            }
        }

        public void Divergence(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);

                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];

                    float right = VelocityXRead[rightIndex] * faceRight;
                    float left = VelocityXRead[leftIndex] * faceLeft;
                    float up = VelocityZRead[upIndex] * faceUp;
                    float down = VelocityZRead[downIndex] * faceDown;

                    divergence[index] = (-0.5f * (right - left + up - down) + externalDivergence[index]) * ObstacleMask[index];
                }

            }
        }

        public void Jacobi(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);

                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            PressureWrite[index] = 0f;
                            continue;
                        }

                        float faceRight = FaceOpenX[index];
                        float faceLeft = FaceOpenX[leftIndex];
                        float faceUp = FaceOpenZ[index];
                        float faceDown = FaceOpenZ[downIndex];
                        float neighborWeight = faceLeft + faceRight + faceDown + faceUp;
                        if (neighborWeight <= 0f)
                        {
                            PressureWrite[index] = 0f;
                            continue;
                        }

                        PressureWrite[index] = (
                            divergence[index] +
                            PressureRead[leftIndex] * faceLeft +
                            PressureRead[rightIndex] * faceRight +
                            PressureRead[downIndex] * faceDown +
                            PressureRead[upIndex] * faceUp) / neighborWeight;
                    }

            }
        }

        public void PressureGradient(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);
                    float mask = ObstacleMask[index];
                    if (mask <= 0f)
                    {
                        VelocityXWrite[index] = 0f;
                        VelocityZWrite[index] = 0f;
                        continue;
                    }

                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];
                    float pressureCenter = PressureRead[index];
                    float gradientX = 0f;
                    float gradientZ = 0f;
                    float gradientXWeight = 0f;
                    float gradientZWeight = 0f;

                    if (faceRight > 0f)
                    {
                        gradientX += (PressureRead[rightIndex] - pressureCenter) * faceRight;
                        gradientXWeight += faceRight;
                    }

                    if (faceLeft > 0f)
                    {
                        gradientX += (pressureCenter - PressureRead[leftIndex]) * faceLeft;
                        gradientXWeight += faceLeft;
                    }

                    if (faceUp > 0f)
                    {
                        gradientZ += (PressureRead[upIndex] - pressureCenter) * faceUp;
                        gradientZWeight += faceUp;
                    }

                    if (faceDown > 0f)
                    {
                        gradientZ += (pressureCenter - PressureRead[downIndex]) * faceDown;
                        gradientZWeight += faceDown;
                    }

                    if (gradientXWeight > 0f)
                    {
                        gradientX /= gradientXWeight;
                    }

                    if (gradientZWeight > 0f)
                    {
                        gradientZ /= gradientZWeight;
                    }

                    VelocityXWrite[index] = (VelocityXRead[index] - acceleration * gradientX) * mask;
                    VelocityZWrite[index] = (VelocityZRead[index] - acceleration * gradientZ) * mask;
                }

            }
        }

        public void VelocityDiffusion(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    if (mask <= 0f)
                    {
                        targetX[index] = 0f;
                        targetZ[index] = 0f;
                        continue;
                    }

                    int rightIndex = Index(x + 1, z);
                    int leftIndex = Index(x - 1, z);
                    int upIndex = Index(x, z + 1);
                    int downIndex = Index(x, z - 1);
                    float faceRight = FaceOpenX[index];
                    float faceLeft = FaceOpenX[leftIndex];
                    float faceUp = FaceOpenZ[index];
                    float faceDown = FaceOpenZ[downIndex];
                    float neighborWeight = faceLeft + faceRight + faceDown + faceUp;
                    if (neighborWeight <= 0f)
                    {
                        targetX[index] = sourceX[index];
                        targetZ[index] = sourceZ[index];
                        continue;
                    }

                    float neighborAverageX =
                        (sourceX[leftIndex] * faceLeft +
                        sourceX[rightIndex] * faceRight +
                        sourceX[downIndex] * faceDown +
                        sourceX[upIndex] * faceUp) / neighborWeight;
                    float neighborAverageZ =
                        (sourceZ[leftIndex] * faceLeft +
                        sourceZ[rightIndex] * faceRight +
                        sourceZ[downIndex] * faceDown +
                        sourceZ[upIndex] * faceUp) / neighborWeight;

                    targetX[index] = (sourceX[index] + (neighborAverageX - sourceX[index]) * clampedDiffusion) * mask;
                    targetZ[index] = (sourceZ[index] + (neighborAverageZ - sourceZ[index]) * clampedDiffusion) * mask;
                }

            }
        }

        public void ScalarDiffusion(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                    for (int x = 1; x < Width - 1; x++)
                    {
                        int index = Index(x, z);
                        float mask = ObstacleMask[index];
                        if (mask <= 0f)
                        {
                            fieldWrite[index] = fieldRead[index];
                            continue;
                        }

                        int rightIndex = Index(x + 1, z);
                        int leftIndex = Index(x - 1, z);
                        int upIndex = Index(x, z + 1);
                        int downIndex = Index(x, z - 1);
                        float current = fieldRead[index];

                        float faceFlux =
                            (fieldRead[leftIndex] - current) * ObstacleMask[leftIndex] +
                            (fieldRead[rightIndex] - current) * ObstacleMask[rightIndex] +
                            (fieldRead[downIndex] - current) * ObstacleMask[downIndex] +
                            (fieldRead[upIndex] - current) * ObstacleMask[upIndex];
                        fieldWrite[index] = current + faceFlux * mask * clampedDiffusion * 0.25f;
                    }

            }
        }

        public void Thermodynamics(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    if (ObstacleMask[index] <= 0f)
                    {
                        MoistureRead[index] = 0f;
                        MistRead[index] = 0f;
                        RelativeHumidityRead[index] = 0f;
                        localRainfall[index] = 0f;
                        continue;
                    }

                    AtmosphereThermodynamicKernel.Result result = AtmosphereThermodynamicKernel.Advance(
                        TemperatureRead[index], MoistureRead[index], MistRead[index],
                        VelocityXRead[index], VelocityZRead[index], PressureRead[index],
                        WaterMask[index], RoofMask[index] <= 0.5f, settings);
                    TemperatureRead[index] = result.Temperature;
                    MoistureRead[index] = result.Vapor;
                    MistRead[index] = result.Mist;
                    RelativeHumidityRead[index] = result.RelativeHumidity;
                    localRainfall[index] = result.RainGenerated;
                }

            }
        }

        public void Coriolis(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (mask[i] <= 0f)
                {
                    continue;
                }

                float ox = vx[i];
                float oz = vz[i];
                vx[i] = cosA * ox + sinA * oz;
                vz[i] = -sinA * ox + cosA * oz;

            }
        }

        public void Damping(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int index = Index(x, z);
                    float mask = ObstacleMask[index];
                    float dampingScale = DampingMask[index];
                    if (dampingScale < 0f)
                    {
                        dampingScale = 0f;
                    }

                    float cellRetainedVelocity = 1f - damping * dampingScale;
                    if (cellRetainedVelocity < 0f)
                    {
                        cellRetainedVelocity = 0f;
                    }

                    VelocityXRead[index] *= cellRetainedVelocity * mask;
                    VelocityZRead[index] *= cellRetainedVelocity * mask;
                }

            }
        }

        public void WindClamp(int start, int end)
        {
            for (int index = start; index < end; index++)
            {
                float velocityX = VelocityXRead[index];
                float velocityZ = VelocityZRead[index];
                float speedSquared = velocityX * velocityX + velocityZ * velocityZ;
                if (speedSquared <= maxWindSpeedSquared)
                {
                    continue;
                }

                float scale = maxWindSpeed / Mathf.Sqrt(speedSquared);
                VelocityXRead[index] = velocityX * scale;
                VelocityZRead[index] = velocityZ * scale;

            }
        }

        public void ResidueDiffusion(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = Index(x, z);
                    if (ObstacleMask[i] <= 0f) { write[i] = 0f; continue; }
                    float center = read[i];
                    float flux = 0f;

                    if (x < Width - 2) flux += (read[i + 1] - center) * FaceOpenX[i];
                    if (x > 1) flux += (read[i - 1] - center) * FaceOpenX[i - 1];
                    if (z < Height - 2) flux += (read[i + Width] - center) * FaceOpenZ[i];
                    if (z > 1) flux += (read[i - Width] - center) * FaceOpenZ[i - Width];
                    write[i] = center + rate * flux;
                }

            }
        }

        public void CompressibleSetup(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f || x == 0 || z == 0 || x == Width - 1 || z == Height - 1)
                    {
                        alpha[i] = 0f; beta[i] = 0f; pn[i] = 0f; rhs[i] = 0f;
                        continue;
                    }
                    alpha[i] = alphaBase;
                    beta[i] = RoofMask[i] <= 0.5f ? sky : 0f;
                    pn[i] = stored[i] * toSolver;
                    float outflow =
                        0.5f * (vx[i] + vx[i + 1]) * FaceOpenX[i] - 0.5f * (vx[i - 1] + vx[i]) * FaceOpenX[i - 1]
                        + 0.5f * (vz[i] + vz[i + Width]) * FaceOpenZ[i] - 0.5f * (vz[i - Width] + vz[i]) * FaceOpenZ[i - Width];
                    rhs[i] = (externalDivergence[i] * ObstacleMask[i] - outflow) / h;
                }

            }
        }

        public void CompressibleSweep(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) { write[i] = 0f; continue; }
                    float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                    float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                    if (diag <= 0f) { write[i] = 0f; continue; }
                    write[i] = (rhs[i] + alpha[i] * pn[i] + read[i - 1] * fl + read[i + 1] * fr
                        + read[i - Width] * fd + read[i + Width] * fu) / diag;
                }

            }
        }

        public void CompressibleSor(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                float rowMax = rowDelta[z];
                for (int x = ((1 + z) & 1) == color ? 1 : 2; x < Width - 1; x += 2)
                {
                    int i = z * Width + x;
                    if (ObstacleMask[i] <= 0f) { p[i] = 0f; continue; }
                    float fl = FaceOpenX[i - 1], fr = FaceOpenX[i], fd = FaceOpenZ[i - Width], fu = FaceOpenZ[i];
                    float diag = fl + fr + fd + fu + alpha[i] + beta[i];
                    if (diag <= 0f) { p[i] = 0f; continue; }
                    float gaussSeidel = (rhs[i] + alpha[i] * pn[i] + p[i - 1] * fl + p[i + 1] * fr
                        + p[i - Width] * fd + p[i + Width] * fu) / diag;
                    float change = omegaMap[i] * (gaussSeidel - p[i]);
                    p[i] = p[i] + change;
                    float magnitude = change < 0f ? -change : change;
                    if (magnitude > rowMax) rowMax = magnitude;
                }
                rowDelta[z] = rowMax;

            }
        }

        public void CompressiblePackedSor(int start, int end)
        {
            for (int z = start; z < end; z++)
            {
                for (int x = ((1 + z) & 1) == color ? 1 : 2; x < Width - 1; x += 2)
                {
                    int i = z * Width + x;
                    int r = i * 6;
                    p[i] = rec[r + 5] * p[i] + rec[r + 4] + rec[r] * p[i - 1] + rec[r + 1] * p[i + 1] + rec[r + 2] * p[i - Width] + rec[r + 3] * p[i + Width];
                }

            }
        }

        private void TraceBackward(int x, int z, float velocityX, float velocityZ, float dt, out float pastX, out float pastZ)
        {
            pastX = x - dt * velocityX;
            pastZ = z - dt * velocityZ;

            if (pastX < 0.5f)
            {
                pastX = 0.5f;
            }
            else if (pastX > Width - 1.5f)
            {
                pastX = Width - 1.5f;
            }

            if (pastZ < 0.5f)
            {
                pastZ = 0.5f;
            }
            else if (pastZ > Height - 1.5f)
            {
                pastZ = Height - 1.5f;
            }
        }
        private static void TraceBackwardUnbounded(int x, int z, float velocityX, float velocityZ, float dt, out float pastX, out float pastZ)
        {
            pastX = x - dt * velocityX;
            pastZ = z - dt * velocityZ;
        }
        private float BilinearSample(float* source, float x, float z)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;

            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            return
                s0 * (t0 * source[Index(x0, z0)] + t1 * source[Index(x0, z1)]) +
                s1 * (t0 * source[Index(x1, z0)] + t1 * source[Index(x1, z1)]);
        }
        private float BilinearSampleOpenAir(float* source, float x, float z, float fallback)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;

            float s1 = x - x0;
            float s0 = 1f - s1;
            float t1 = z - z0;
            float t0 = 1f - t1;

            int index00 = Index(x0, z0);
            int index01 = Index(x0, z1);
            int index10 = Index(x1, z0);
            int index11 = Index(x1, z1);
            float weight00 = s0 * t0 * ObstacleMask[index00];
            float weight01 = s0 * t1 * ObstacleMask[index01];
            float weight10 = s1 * t0 * ObstacleMask[index10];
            float weight11 = s1 * t1 * ObstacleMask[index11];
            float totalWeight = weight00 + weight01 + weight10 + weight11;
            if (totalWeight <= 0.0001f)
            {
                return fallback;
            }

            return
                (source[index00] * weight00 +
                source[index01] * weight01 +
                source[index10] * weight10 +
                source[index11] * weight11) / totalWeight;
        }
        private float BilinearSampleOxygen(byte* source, float x, float z, byte fallback)
        {
            int x0 = (int)x;
            int x1 = x0 + 1;
            int z0 = (int)z;
            int z1 = z0 + 1;
            float sx = x - x0;
            float sz = z - z0;
            int i00 = Index(x0, z0);
            int i01 = Index(x0, z1);
            int i10 = Index(x1, z0);
            int i11 = Index(x1, z1);
            float w00 = (1f - sx) * (1f - sz) * ObstacleMask[i00];
            float w01 = (1f - sx) * sz * ObstacleMask[i01];
            float w10 = sx * (1f - sz) * ObstacleMask[i10];
            float w11 = sx * sz * ObstacleMask[i11];
            float total = w00 + w01 + w10 + w11;
            if (total <= 0.0001f) return fallback;
            return (source[i00] * w00 + source[i01] * w01
                + source[i10] * w10 + source[i11] * w11) / total;
        }
        private float SampleVelocityXWithOpenBoundary(float* source, float x, float z, float ambientWindSpeed)
        {

            return BilinearSample(source, ClampToDomainX(x), ClampToDomainZ(z));
        }
        private float SampleVelocityZWithOpenBoundary(float* source, float x, float z)
        {
            return BilinearSample(source, ClampToDomainX(x), ClampToDomainZ(z));
        }
        private float ClampToDomainX(float x)
        {
            if (x < 0.5f)
            {
                return 0.5f;
            }

            if (x > Width - 1.5f)
            {
                return Width - 1.5f;
            }

            return x;
        }
        private float ClampToDomainZ(float z)
        {
            if (z < 0.5f)
            {
                return 0.5f;
            }

            if (z > Height - 1.5f)
            {
                return Height - 1.5f;
            }

            return z;
        }
        private int Index(int x, int z)
        {
            return z * Width + x;
        }
        private static byte QuantizeOxygen(float value)
        {
            return ClampOxygenPercent(Mathf.RoundToInt(value));
        }
        private static byte ClampOxygenPercent(int value)
        {
            if (value < 0) return 0;
            if (value > 100) return 100;
            return (byte)value;
        }
    }
#if BURST_AOT
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
#endif
    public static unsafe class BurstEntry
    {
#if BURST_AOT
        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
#endif
        public static void Execute(int operation, IntPtr address, int start, int end)
        {
            if (operation == -1)
            {
                int* info = (int*)address;
                info[0] = 1;
                info[1] = sizeof(BurstContext);
                info[2] = sizeof(BurstSettings);
                info[3] = BurstAbi.Fingerprint;
                return;
            }
            BurstContext* context = (BurstContext*)address;
            switch (operation)
            {
                case 0: context->GroundEnergy(start, end); break;
                case 1: context->PassiveAdvection(start, end); break;
                case 2: context->PassiveDiffusion(start, end); break;
                case 3: context->VelocityAdvection(start, end); break;
                case 4: context->ScalarAdvection(start, end); break;
                case 5: context->OxygenAdvection(start, end); break;
                case 6: context->OxygenDiffusion(start, end); break;
                case 7: context->Divergence(start, end); break;
                case 8: context->Jacobi(start, end); break;
                case 9: context->PressureGradient(start, end); break;
                case 10: context->VelocityDiffusion(start, end); break;
                case 11: context->ScalarDiffusion(start, end); break;
                case 12: context->Thermodynamics(start, end); break;
                case 13: context->Coriolis(start, end); break;
                case 14: context->Damping(start, end); break;
                case 15: context->WindClamp(start, end); break;
                case 16: context->ResidueDiffusion(start, end); break;
                case 17: context->CompressibleSetup(start, end); break;
                case 18: context->CompressibleSweep(start, end); break;
                case 19: context->CompressibleSor(start, end); break;
                case 20: context->CompressiblePackedSor(start, end); break;
            }
        }
    }
}
