
using System;
using AtmosphereOverhaul.Simulation.Burst;
namespace AtmosphereOverhaul.Simulation
{
    public sealed partial class LocalAtmosphereEngine
    {

        public bool BurstEnabled { get; set; } = true;
        private unsafe bool TryBurstGroundEnergy(float[] obstacle, float[] roofMask, float[] groundT, float[] groundA, float[] groundK, float[] groundMin, float[] groundMax, float[] roofA, float[] roofK, float[] canopy, float[] airT, float[] transp, float[] tempDeltas, float[] moistureDeltas, float sunPowerEffective, bool doEvap, LocalAtmosphereSettings s, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_obstacle = obstacle)
            fixed (float* p_roofMask = roofMask)
            fixed (float* p_groundT = groundT)
            fixed (float* p_groundA = groundA)
            fixed (float* p_groundK = groundK)
            fixed (float* p_groundMin = groundMin)
            fixed (float* p_groundMax = groundMax)
            fixed (float* p_roofA = roofA)
            fixed (float* p_roofK = roofK)
            fixed (float* p_canopy = canopy)
            fixed (float* p_airT = airT)
            fixed (float* p_transp = transp)
            fixed (float* p_tempDeltas = tempDeltas)
            fixed (float* p_moistureDeltas = moistureDeltas)
            fixed (float* p_GroundTemperature = GroundTemperature)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.obstacle = p_obstacle;
                context.roofMask = p_roofMask;
                context.groundT = p_groundT;
                context.groundA = p_groundA;
                context.groundK = p_groundK;
                context.groundMin = p_groundMin;
                context.groundMax = p_groundMax;
                context.roofA = p_roofA;
                context.roofK = p_roofK;
                context.canopy = p_canopy;
                context.airT = p_airT;
                context.transp = p_transp;
                context.tempDeltas = p_tempDeltas;
                context.moistureDeltas = p_moistureDeltas;
                context.sunPowerEffective = sunPowerEffective;
                context.doEvap = doEvap;
                context.GroundTemperature = p_GroundTemperature;
                context.settings = BurstSettings.From(s);
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(0, (IntPtr)(&context), start, end, 1);
            }
            return true;
        }

        private unsafe bool TryBurstPassiveAdvection(float[] velocityX, float[] velocityZ, float[] source, float[] target, float dt, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_velocityX = velocityX)
            fixed (float* p_velocityZ = velocityZ)
            fixed (float* p_source = source)
            fixed (float* p_target = target)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.velocityX = p_velocityX;
                context.velocityZ = p_velocityZ;
                context.source = p_source;
                context.target = p_target;
                context.dt = dt;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(1, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstPassiveDiffusion(float[] readBuffer, float[] writeBuffer, float clampedDiffusion, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_readBuffer = readBuffer)
            fixed (float* p_writeBuffer = writeBuffer)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.readBuffer = p_readBuffer;
                context.writeBuffer = p_writeBuffer;
                context.clampedDiffusion = clampedDiffusion;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(2, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstVelocityAdvection(float[] sourceX, float[] sourceZ, float[] targetX, float[] targetZ, float dt, float ambientWindEast, float ambientWindNorth, float ambientNudgeFraction, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_sourceX = sourceX)
            fixed (float* p_sourceZ = sourceZ)
            fixed (float* p_targetX = targetX)
            fixed (float* p_targetZ = targetZ)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_RoofMask = RoofMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.sourceX = p_sourceX;
                context.sourceZ = p_sourceZ;
                context.targetX = p_targetX;
                context.targetZ = p_targetZ;
                context.dt = dt;
                context.ambientWindEast = ambientWindEast;
                context.ambientWindNorth = ambientWindNorth;
                context.ambientNudgeFraction = ambientNudgeFraction;
                context.ObstacleMask = p_ObstacleMask;
                context.RoofMask = p_RoofMask;
                BurstBackend.Execute(3, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstScalarAdvection(float[] velocityX, float[] velocityZ, float[] source, float[] target, float dt, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_velocityX = velocityX)
            fixed (float* p_velocityZ = velocityZ)
            fixed (float* p_source = source)
            fixed (float* p_target = target)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.velocityX = p_velocityX;
                context.velocityZ = p_velocityZ;
                context.source = p_source;
                context.target = p_target;
                context.dt = dt;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(4, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstOxygenAdvection(float[] velocityX, float[] velocityZ, byte[] source, byte[] target, byte ambient, float relaxation, float dt, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_velocityX = velocityX)
            fixed (float* p_velocityZ = velocityZ)
            fixed (byte* p_oxygenSource = source)
            fixed (byte* p_oxygenTarget = target)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_RoofMask = RoofMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.velocityX = p_velocityX;
                context.velocityZ = p_velocityZ;
                context.oxygenSource = p_oxygenSource;
                context.oxygenTarget = p_oxygenTarget;
                context.ambient = ambient;
                context.relaxation = relaxation;
                context.dt = dt;
                context.ObstacleMask = p_ObstacleMask;
                context.RoofMask = p_RoofMask;
                BurstBackend.Execute(5, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstOxygenDiffusion(byte[] source, byte[] target, float[] res, float[] resOut, float rate, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (byte* p_oxygenSource = source)
            fixed (byte* p_oxygenTarget = target)
            fixed (float* p_res = res)
            fixed (float* p_resOut = resOut)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.oxygenSource = p_oxygenSource;
                context.oxygenTarget = p_oxygenTarget;
                context.res = p_res;
                context.resOut = p_resOut;
                context.rate = rate;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(6, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstDivergence(int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_VelocityXRead = VelocityX.Read)
            fixed (float* p_VelocityZRead = VelocityZ.Read)
            fixed (float* p_divergence = divergence)
            fixed (float* p_externalDivergence = externalDivergence)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.VelocityXRead = p_VelocityXRead;
                context.VelocityZRead = p_VelocityZRead;
                context.divergence = p_divergence;
                context.externalDivergence = p_externalDivergence;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(7, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstJacobi(int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_PressureRead = Pressure.Read)
            fixed (float* p_PressureWrite = Pressure.Write)
            fixed (float* p_divergence = divergence)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.PressureRead = p_PressureRead;
                context.PressureWrite = p_PressureWrite;
                context.divergence = p_divergence;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(8, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstPressureGradient(float acceleration, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_VelocityXRead = VelocityX.Read)
            fixed (float* p_VelocityXWrite = VelocityX.Write)
            fixed (float* p_VelocityZRead = VelocityZ.Read)
            fixed (float* p_VelocityZWrite = VelocityZ.Write)
            fixed (float* p_PressureRead = Pressure.Read)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.acceleration = acceleration;
                context.VelocityXRead = p_VelocityXRead;
                context.VelocityXWrite = p_VelocityXWrite;
                context.VelocityZRead = p_VelocityZRead;
                context.VelocityZWrite = p_VelocityZWrite;
                context.PressureRead = p_PressureRead;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(9, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstVelocityDiffusion(float[] sourceX, float[] sourceZ, float[] targetX, float[] targetZ, float clampedDiffusion, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_sourceX = sourceX)
            fixed (float* p_sourceZ = sourceZ)
            fixed (float* p_targetX = targetX)
            fixed (float* p_targetZ = targetZ)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.sourceX = p_sourceX;
                context.sourceZ = p_sourceZ;
                context.targetX = p_targetX;
                context.targetZ = p_targetZ;
                context.clampedDiffusion = clampedDiffusion;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(10, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstScalarDiffusion(float clampedDiffusion, AtmosphereField field, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_fieldRead = field.Read)
            fixed (float* p_fieldWrite = field.Write)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.clampedDiffusion = clampedDiffusion;
                context.fieldRead = p_fieldRead;
                context.fieldWrite = p_fieldWrite;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(11, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstThermodynamics(LocalAtmosphereSettings settings, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_VelocityXRead = VelocityX.Read)
            fixed (float* p_VelocityZRead = VelocityZ.Read)
            fixed (float* p_PressureRead = Pressure.Read)
            fixed (float* p_TemperatureRead = Temperature.Read)
            fixed (float* p_MoistureRead = Moisture.Read)
            fixed (float* p_MistRead = Mist.Read)
            fixed (float* p_RelativeHumidityRead = RelativeHumidity.Read)
            fixed (float* p_localRainfall = localRainfall)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_RoofMask = RoofMask)
            fixed (float* p_WaterMask = WaterMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.VelocityXRead = p_VelocityXRead;
                context.VelocityZRead = p_VelocityZRead;
                context.PressureRead = p_PressureRead;
                context.TemperatureRead = p_TemperatureRead;
                context.MoistureRead = p_MoistureRead;
                context.MistRead = p_MistRead;
                context.RelativeHumidityRead = p_RelativeHumidityRead;
                context.localRainfall = p_localRainfall;
                context.ObstacleMask = p_ObstacleMask;
                context.RoofMask = p_RoofMask;
                context.WaterMask = p_WaterMask;
                context.settings = BurstSettings.From(settings);
                BurstBackend.Execute(12, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstCoriolis(float[] vx, float[] vz, float[] mask, float cosA, float sinA, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_vx = vx)
            fixed (float* p_vz = vz)
            fixed (float* p_mask = mask)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.vx = p_vx;
                context.vz = p_vz;
                context.mask = p_mask;
                context.cosA = cosA;
                context.sinA = sinA;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(13, (IntPtr)(&context), start, end, 1);
            }
            return true;
        }

        private unsafe bool TryBurstDamping(float damping, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_VelocityXRead = VelocityX.Read)
            fixed (float* p_VelocityZRead = VelocityZ.Read)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_DampingMask = DampingMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.damping = damping;
                context.VelocityXRead = p_VelocityXRead;
                context.VelocityZRead = p_VelocityZRead;
                context.ObstacleMask = p_ObstacleMask;
                context.DampingMask = p_DampingMask;
                BurstBackend.Execute(14, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstWindClamp(float maxWindSpeed, float maxWindSpeedSquared, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_VelocityXRead = VelocityX.Read)
            fixed (float* p_VelocityZRead = VelocityZ.Read)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.maxWindSpeed = maxWindSpeed;
                context.maxWindSpeedSquared = maxWindSpeedSquared;
                context.VelocityXRead = p_VelocityXRead;
                context.VelocityZRead = p_VelocityZRead;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(15, (IntPtr)(&context), start, end, 1);
            }
            return true;
        }

        private unsafe bool TryBurstResidueDiffusion(float[] read, float[] write, float rate, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_read = read)
            fixed (float* p_write = write)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.read = p_read;
                context.write = p_write;
                context.rate = rate;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(16, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstCompressibleSetup(float[] vx, float[] vz, float[] alpha, float[] beta, float[] pn, float[] rhs, float[] stored, float alphaBase, float sky, float toSolver, float h, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_vx = vx)
            fixed (float* p_vz = vz)
            fixed (float* p_alpha = alpha)
            fixed (float* p_beta = beta)
            fixed (float* p_pn = pn)
            fixed (float* p_rhs = rhs)
            fixed (float* p_stored = stored)
            fixed (float* p_externalDivergence = externalDivergence)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_RoofMask = RoofMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.vx = p_vx;
                context.vz = p_vz;
                context.alpha = p_alpha;
                context.beta = p_beta;
                context.pn = p_pn;
                context.rhs = p_rhs;
                context.stored = p_stored;
                context.alphaBase = alphaBase;
                context.sky = sky;
                context.toSolver = toSolver;
                context.h = h;
                context.externalDivergence = p_externalDivergence;
                context.ObstacleMask = p_ObstacleMask;
                context.RoofMask = p_RoofMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(17, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstCompressibleSweep(float[] read, float[] write, float[] alpha, float[] beta, float[] pn, float[] rhs, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_read = read)
            fixed (float* p_write = write)
            fixed (float* p_alpha = alpha)
            fixed (float* p_beta = beta)
            fixed (float* p_pn = pn)
            fixed (float* p_rhs = rhs)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.read = p_read;
                context.write = p_write;
                context.alpha = p_alpha;
                context.beta = p_beta;
                context.pn = p_pn;
                context.rhs = p_rhs;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(18, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstCompressibleSor(float[] p, float[] alpha, float[] beta, float[] pn, float[] rhs, float[] omegaMap, float[] rowDelta, int color, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_p = p)
            fixed (float* p_alpha = alpha)
            fixed (float* p_beta = beta)
            fixed (float* p_pn = pn)
            fixed (float* p_rhs = rhs)
            fixed (float* p_omegaMap = omegaMap)
            fixed (float* p_rowDelta = rowDelta)
            fixed (float* p_ObstacleMask = ObstacleMask)
            fixed (float* p_FaceOpenX = FaceOpenX)
            fixed (float* p_FaceOpenZ = FaceOpenZ)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.p = p_p;
                context.alpha = p_alpha;
                context.beta = p_beta;
                context.pn = p_pn;
                context.rhs = p_rhs;
                context.omegaMap = p_omegaMap;
                context.rowDelta = p_rowDelta;
                context.color = color;
                context.ObstacleMask = p_ObstacleMask;
                context.FaceOpenX = p_FaceOpenX;
                context.FaceOpenZ = p_FaceOpenZ;
                BurstBackend.Execute(19, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }

        private unsafe bool TryBurstCompressiblePackedSor(float[] p, float[] rec, int color, int start, int end)
        {
            if (!BurstEnabled || !BurstBackend.Enabled || !BurstBackend.Available) return false;
            fixed (float* p_p = p)
            fixed (float* p_rec = rec)
            fixed (float* p_ObstacleMask = ObstacleMask)
            {
                BurstContext context = new BurstContext();
                context.Width = Width; context.Height = Height;
                context.p = p_p;
                context.rec = p_rec;
                context.color = color;
                context.ObstacleMask = p_ObstacleMask;
                BurstBackend.Execute(20, (IntPtr)(&context), start, end, Width);
            }
            return true;
        }
    }
}
