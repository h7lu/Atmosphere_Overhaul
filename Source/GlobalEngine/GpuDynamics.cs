using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed partial class GpuWaveDevice
    {
        private float[] dynamicsInput, dynamicsOutput;

        internal void InitializeDynamics(string directory, int[] donors, double[] geometry, int n, int e,
            string shaderName = "Dynamics.hlsl", string label = "GPU-MUSCL-reconstructedC-v3")
        {
            managed.InitializeDynamics(shaderName, donors, geometry);
            dynamicsInput = new float[33 * n + 8 * e]; dynamicsOutput = new float[26 * n + 8 * e];
            Description += "; dynamics=" + label + "-WebGPU-FP32";
        }

        internal void Dynamics(GlobalAtmosphereV2DryCore core, GlobalAtmosphereV2State state, float[] ps, float[] theta, float[] wind)
        {
            int n = core.Mesh.CellCount, e = core.Mesh.EdgeCount;
            Array.Copy(state.SurfacePressurePascals, 0, dynamicsInput, 0, n);
            Array.Copy(state.PotentialTemperatureKelvin, 0, dynamicsInput, n, 8 * n);
            Array.Copy(state.EdgeNormalWindMetersPerSecond, 0, dynamicsInput, 9 * n, 8 * e);
            Array.Copy(core.LayerCenterPressurePascals, 0, dynamicsInput, 9 * n + 8 * e, 8 * n);
            Array.Copy(core.LayerTemperatureKelvin, 0, dynamicsInput, 17 * n + 8 * e, 8 * n);
            Array.Copy(core.LayerGeopotentialSquareMetersPerSecondSquared, 0, dynamicsInput, 25 * n + 8 * e, 8 * n);
            managed.Dynamics(dynamicsInput, dynamicsOutput);
            Array.Copy(dynamicsOutput, 0, ps, 0, n);
            Array.Copy(dynamicsOutput, n, theta, 0, 8 * n);
            Array.Copy(dynamicsOutput, 9 * n, wind, 0, 8 * e);
            Array.Copy(dynamicsOutput, 9 * n + 8 * e, core.VerticalMassFluxPascalsPerSecond, 0, 9 * n);
            Array.Copy(dynamicsOutput, 18 * n + 8 * e, core.HorizontalLayerMassDivergencePascalsPerSecond, 0, 8 * n);
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        internal bool GpuDynamicsEnabled;

        internal static double NativeAgreementTolerance = 2e-5;

        internal static double MassClosureTolerance = 1e-6;

        internal static double IndependentWaveAuditTolerance = 2e-7;
        internal double LastDynamicsMs;

        internal void EnableGpuDynamics(string directory, string shaderName = "Dynamics.hlsl")
        {
            if (gpuWaveDevice == null) throw new InvalidOperationException("GPU wave device required");
            int n = Mesh.CellCount, e = Mesh.EdgeCount;
            var donors = new int[2 * e]; var geo = new double[11 * e + 9 * n];
            for (int edge = 0; edge < e; edge++)
            {
                donors[edge] = monotoneTransport.UpstreamCell(edge, true);
                donors[e + edge] = monotoneTransport.UpstreamCell(edge, false);
            }
            if (VectorInvariantMomentum && shaderName == "Dynamics.hlsl")
            {

                gpuWaveDevice.InitializeDynamics(directory, donors, VectorInvariant.PackGpu(HyperviscosityDivergent, HyperviscosityRotational, KineticEnergyVertexBlend),
                    n, e, "DynamicsVI.hlsl", "GPU-vi-trisk-clust25-v1");
                GpuDynamicsEnabled = true;
                return;
            }
            for (int edge = 0; edge < e; edge++)
            {
                Vector3 normal = EdgeNormal(edge), mid = EdgeMidpoint(edge);
                geo[edge] = normal.x; geo[e + edge] = normal.y; geo[2 * e + edge] = normal.z;
                geo[3 * e + edge] = mid.x; geo[4 * e + edge] = mid.y; geo[5 * e + edge] = mid.z;
                geo[6 * e + edge] = CoriolisParameter(Mathf.Asin(Mathf.Clamp(mid.y, -1, 1)));
            }
            for (int c = 0; c < n; c++)
            {
                Vector3 center = CellVector(c), east = LocalEast(center), north = Vector3.Cross(east, center).normalized;
                int b = 11 * e;
                geo[b + c] = east.x; geo[b + n + c] = east.y; geo[b + 2 * n + c] = east.z;
                geo[b + 3 * n + c] = north.x; geo[b + 4 * n + c] = north.y; geo[b + 5 * n + c] = north.z;
                double xx = 0, xy = 0, yy = 0;
                for (int slot = Mesh.CellEdgeOffsets[c]; slot < Mesh.CellEdgeOffsets[c + 1]; slot++)
                {
                    Vector3 normal = EdgeNormal(Mesh.CellEdgeIds[slot]);
                    normal -= Vector3.Dot(normal, center) * center; normal.Normalize();
                    double x = Vector3.Dot(normal, east), y = Vector3.Dot(normal, north);
                    geo[7 * e + slot] = x; geo[9 * e + slot] = y;
                    xx += x * x; xy += x * y; yy += y * y;
                }
                geo[b + 6 * n + c] = xx; geo[b + 7 * n + c] = xy; geo[b + 8 * n + c] = yy;
            }
            gpuWaveDevice.InitializeDynamics(directory, donors, geo, n, e, shaderName); GpuDynamicsEnabled = true;
        }

        partial void EvaluateNativeDynamics(GlobalAtmosphereV2State state, GlobalAtmosphereV2DryStepOptions options,
            float[] pressure, float[] theta, float[] wind, ref bool handled)
        {
            if (!GpuDynamicsEnabled) return;

            if (!options.ApplyCoriolis || !options.ApplyPressureGradient
                || !options.EvolveSurfacePressure || !options.TransportPotentialTemperature
                || !options.TransportHorizontalMomentum || !options.TransportVerticalMomentum) return;
            HydrostaticReconstructionV2.Compute(state, VerticalCoordinate, SurfaceElevationMeters,
                LayerCenterPressurePascals, LayerTemperatureKelvin,
                InterfaceGeopotentialSquareMetersPerSecondSquared, LayerGeopotentialSquareMetersPerSecondSquared);
            for (int c = 0; c < Mesh.CellCount; c++)
                pressureDepthPascals[c] = state.SurfacePressurePascals[c] - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            gpuWaveDevice.Dynamics(this, state, pressure, theta, wind);
            handled = true;
        }
    }
}
