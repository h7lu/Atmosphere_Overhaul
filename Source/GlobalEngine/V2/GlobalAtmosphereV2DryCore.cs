using UnityEngine;

namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal readonly struct GlobalAtmosphereV2DryStepOptions
    {
        public readonly bool EvolveSurfacePressure;
        public readonly bool TransportPotentialTemperature;
        public readonly bool TransportVerticalMomentum;
        public readonly bool TransportHorizontalMomentum;
        public readonly bool ApplyPressureGradient;
        public readonly bool ApplyCoriolis;

        public GlobalAtmosphereV2DryStepOptions(
            bool evolveSurfacePressure,
            bool transportPotentialTemperature,
            bool transportVerticalMomentum,
            bool applyPressureGradient = true,
            bool applyCoriolis = true,
            bool transportHorizontalMomentum = false)
        {
            EvolveSurfacePressure = evolveSurfacePressure;
            TransportPotentialTemperature = transportPotentialTemperature;
            TransportVerticalMomentum = transportVerticalMomentum;
            ApplyPressureGradient = applyPressureGradient;
            ApplyCoriolis = applyCoriolis;
            TransportHorizontalMomentum = transportHorizontalMomentum;
        }

        public static GlobalAtmosphereV2DryStepOptions FullDry
        {
            get { return new GlobalAtmosphereV2DryStepOptions(true, true, true, true, true, true); }
        }
    }

    internal sealed partial class GlobalAtmosphereV2DryCore
    {
        private const float MinimumPressureDepthPascals = 1000f;

        public readonly IcosahedralAtmosphereMeshV2 Mesh;
        public readonly HybridPressureCoordinateV2 VerticalCoordinate;
        public readonly GlobalAtmosphereV2State State;
        public readonly float[] SurfaceElevationMeters;
        public readonly float[] LayerCenterPressurePascals;
        public readonly float[] LayerTemperatureKelvin;
        public readonly float[] InterfaceGeopotentialSquareMetersPerSecondSquared;
        public readonly float[] LayerGeopotentialSquareMetersPerSecondSquared;
        public readonly float[] HorizontalLayerMassDivergencePascalsPerSecond;
        public readonly float[] VerticalMassFluxPascalsPerSecond;
        public float LastEffectiveInternalTimeStepSeconds { get; private set; }
        public float LastEstimatedExternalModeSpeedMetersPerSecond { get; private set; }
        public float LastEstimatedFastModeCourant { get; private set; }

        private readonly GlobalAtmosphereV2State predictorState;
        private readonly GlobalAtmosphereV2State correctorState;
        private readonly float minimumPrimalEdgeDistanceMeters;

        private readonly float[] pressureDepthPascals;
        private readonly float[] pressureDepthGradient;
        private readonly float[] firstSurfacePressureTendency;
        private readonly float[] secondSurfacePressureTendency;
        private readonly float[] firstThetaContentTendency;
        private readonly float[] secondThetaContentTendency;
        private readonly float[] firstWindTendency;
        private readonly float[] secondWindTendency;
        private readonly float[] thirdSurfacePressureTendency;
        private readonly float[] thirdThetaContentTendency;
        private readonly float[] thirdWindTendency;
        private readonly float[] edgeScratch;
        private readonly float[] cellScratch;
        private readonly float[] cellWindX;
        private readonly float[] cellWindY;
        private readonly float[] cellWindZ;
        private readonly float[] cellAccelerationX;
        private readonly float[] cellAccelerationY;
        private readonly float[] cellAccelerationZ;
        private readonly MonotoneTransportV2 monotoneTransport;
        private readonly float[] projectionSolution;
        private readonly float[] projectionResidual;
        private readonly float[] projectionDirection;
        private readonly float[] projectionOperatorDirection;

        public GlobalAtmosphereV2DryCore(
            IcosahedralAtmosphereMeshV2 mesh,
            HybridPressureCoordinateV2 verticalCoordinate = null)
        {
            Mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            VerticalCoordinate = verticalCoordinate ?? HybridPressureCoordinateV2.CreateInitialFixedTop();
            State = new GlobalAtmosphereV2State(mesh.CellCount, mesh.EdgeCount);
            predictorState = new GlobalAtmosphereV2State(mesh.CellCount, mesh.EdgeCount);
            correctorState = new GlobalAtmosphereV2State(mesh.CellCount, mesh.EdgeCount);
            SurfaceElevationMeters = new float[mesh.CellCount];
            int layerCellCount = mesh.CellCount * GlobalAtmosphereV2Constants.LayerCount;
            int layerEdgeCount = mesh.EdgeCount * GlobalAtmosphereV2Constants.LayerCount;
            LayerCenterPressurePascals = new float[layerCellCount];
            LayerTemperatureKelvin = new float[layerCellCount];
            InterfaceGeopotentialSquareMetersPerSecondSquared =
                new float[mesh.CellCount * GlobalAtmosphereV2Constants.InterfaceCount];
            LayerGeopotentialSquareMetersPerSecondSquared = new float[layerCellCount];
            HorizontalLayerMassDivergencePascalsPerSecond = new float[layerCellCount];
            VerticalMassFluxPascalsPerSecond =
                new float[mesh.CellCount * GlobalAtmosphereV2Constants.InterfaceCount];
            pressureDepthPascals = new float[mesh.CellCount];
            pressureDepthGradient = new float[mesh.EdgeCount];
            firstSurfacePressureTendency = new float[mesh.CellCount];
            secondSurfacePressureTendency = new float[mesh.CellCount];
            firstThetaContentTendency = new float[layerCellCount];
            secondThetaContentTendency = new float[layerCellCount];
            firstWindTendency = new float[layerEdgeCount];
            secondWindTendency = new float[layerEdgeCount];
            thirdSurfacePressureTendency = new float[mesh.CellCount];
            thirdThetaContentTendency = new float[layerCellCount];
            thirdWindTendency = new float[layerEdgeCount];
            edgeScratch = new float[mesh.EdgeCount];
            cellScratch = new float[mesh.CellCount];
            cellWindX = new float[mesh.CellCount];
            cellWindY = new float[mesh.CellCount];
            cellWindZ = new float[mesh.CellCount];
            cellAccelerationX = new float[mesh.CellCount];
            cellAccelerationY = new float[mesh.CellCount];
            cellAccelerationZ = new float[mesh.CellCount];
            monotoneTransport = new MonotoneTransportV2(mesh);
            projectionSolution = new float[mesh.CellCount];
            projectionResidual = new float[mesh.CellCount];
            projectionDirection = new float[mesh.CellCount];
            projectionOperatorDirection = new float[mesh.CellCount];
            minimumPrimalEdgeDistanceMeters = float.PositiveInfinity;
            for (int edge = 0; edge < mesh.EdgeCount; edge++)
            {
                minimumPrimalEdgeDistanceMeters = Math.Min(
                    minimumPrimalEdgeDistanceMeters,
                    mesh.PrimalEdgeDistanceMeters[edge]);
            }
        }

        public void InitializeDryRest(
            float surfacePressurePascals = GlobalAtmosphereV2Constants.StandardPressurePascals,
            float surfacePotentialTemperatureKelvin = 288f,
            float topPotentialTemperatureKelvin = 390f)
        {
            float pressure = Math.Max(
                GlobalAtmosphereV2Constants.ModelTopPressurePascals + MinimumPressureDepthPascals,
                surfacePressurePascals);
            for (int column = 0; column < Mesh.CellCount; column++)
            {
                State.SurfacePressurePascals[column] = pressure;
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    float upward = 1f - VerticalCoordinate.LayerCenterB[layer];
                    State.PotentialTemperatureKelvin[State.LayerCellIndex(column, layer)] = Mathf.Lerp(
                        surfacePotentialTemperatureKelvin,
                        topPotentialTemperatureKelvin,
                        Mathf.Pow(upward, 0.8f));
                }
            }

            Array.Clear(State.EdgeNormalWindMetersPerSecond, 0, State.EdgeNormalWindMetersPerSecond.Length);
            State.ElapsedSeconds = 0.0;
            LastEffectiveInternalTimeStepSeconds = 0f;
            LastEstimatedExternalModeSpeedMetersPerSecond = 0f;
            LastEstimatedFastModeCourant = 0f;
            ReconstructHydrostaticState();
        }

        public void ReconstructHydrostaticState()
        {
            HydrostaticReconstructionV2.Compute(
                State,
                VerticalCoordinate,
                SurfaceElevationMeters,
                LayerCenterPressurePascals,
                LayerTemperatureKelvin,
                InterfaceGeopotentialSquareMetersPerSecondSquared,
                LayerGeopotentialSquareMetersPerSecondSquared);
        }

        internal void ReadLayerDiagnosticFields(int layer, double[] eastWind, double[] northWind,
            double[] theta, double[] mass)
        {
            ReconstructCellVector(State.EdgeNormalWindMetersPerSecond, layer * Mesh.EdgeCount);
            for (int cell = 0; cell < Mesh.CellCount; cell++)
            {
                Vector3 radial = CellVector(cell);
                Vector3 east = LocalEast(radial);
                Vector3 north = Vector3.Cross(east, radial).normalized;
                Vector3 velocity = new Vector3(cellWindX[cell], cellWindY[cell], cellWindZ[cell]);
                eastWind[cell] = Vector3.Dot(velocity, east);
                northWind[cell] = Vector3.Dot(velocity, north);
                theta[cell] = State.PotentialTemperatureKelvin[layer * Mesh.CellCount + cell];
                mass[cell] = LayerCellMassKilograms(cell, layer);
            }
        }

        partial void EvaluateNativeDynamics(GlobalAtmosphereV2State state, GlobalAtmosphereV2DryStepOptions options,
            float[] pressure, float[] theta, float[] wind, ref bool handled);

        private void EvaluateRightHandSide(
            GlobalAtmosphereV2State state,
            GlobalAtmosphereV2DryStepOptions options,
            float[] surfacePressureTendency,
            float[] thetaContentTendency,
            float[] windTendency)
        {
            bool handled = false;
            EvaluateNativeDynamics(state, options, surfacePressureTendency, thetaContentTendency, windTendency, ref handled);
            if (handled) return;
            HydrostaticReconstructionV2.Compute(state, VerticalCoordinate, SurfaceElevationMeters,
                LayerCenterPressurePascals, LayerTemperatureKelvin,
                InterfaceGeopotentialSquareMetersPerSecondSquared,
                LayerGeopotentialSquareMetersPerSecondSquared);
            Array.Clear(surfacePressureTendency, 0, surfacePressureTendency.Length);
            Array.Clear(thetaContentTendency, 0, thetaContentTendency.Length);
            Array.Clear(windTendency, 0, windTendency.Length);
            Array.Clear(HorizontalLayerMassDivergencePascalsPerSecond, 0,
                HorizontalLayerMassDivergencePascalsPerSecond.Length);
            Array.Clear(VerticalMassFluxPascalsPerSecond, 0, VerticalMassFluxPascalsPerSecond.Length);

            for (int column = 0; column < Mesh.CellCount; column++)
            {
                pressureDepthPascals[column] = state.SurfacePressurePascals[column]
                    - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            }
            CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(Mesh, pressureDepthPascals, pressureDepthGradient);

            bool vectorInvariant = false;
            if (options.ApplyCoriolis && options.TransportHorizontalMomentum)
            {
                TryVectorInvariantMomentum(state, windTendency, ref vectorInvariant);
            }

            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int cellOffset = layer * Mesh.CellCount;
                int edgeOffset = layer * Mesh.EdgeCount;
                if (options.ApplyCoriolis && !vectorInvariant)
                {
                    ComputeCoriolisAcceleration(state.EdgeNormalWindMetersPerSecond, state.SurfacePressurePascals,
                        edgeOffset, windTendency, edgeOffset);
                }
                if (options.ApplyPressureGradient)
                {
                    CopyLayerToScratch(LayerGeopotentialSquareMetersPerSecondSquared, cellOffset, cellScratch);
                    CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(Mesh, cellScratch, edgeScratch);
                    float centerB = VerticalCoordinate.LayerCenterB[layer];
                    for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                    {
                        int a = Mesh.EdgeCellA[edge];
                        int b = Mesh.EdgeCellB[edge];
                        float alphaA = GlobalAtmosphereV2Constants.GasConstantDryAir
                            * LayerTemperatureKelvin[cellOffset + a]
                            / LayerCenterPressurePascals[cellOffset + a];
                        float alphaB = GlobalAtmosphereV2Constants.GasConstantDryAir
                            * LayerTemperatureKelvin[cellOffset + b]
                            / LayerCenterPressurePascals[cellOffset + b];
                        windTendency[edgeOffset + edge] += -edgeScratch[edge]
                            - 0.5f * (alphaA + alphaB) * centerB * pressureDepthGradient[edge];
                    }
                }

                if (options.EvolveSurfacePressure || options.TransportPotentialTemperature
                    || options.TransportVerticalMomentum || options.TransportHorizontalMomentum)
                {
                    float deltaB = VerticalCoordinate.LayerDeltaB[layer];
                    for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                    {
                        int a = Mesh.EdgeCellA[edge];
                        int b = Mesh.EdgeCellB[edge];
                        float edgeDepth = 0.5f * (pressureDepthPascals[a] + pressureDepthPascals[b]);
                        edgeScratch[edge] = state.EdgeNormalWindMetersPerSecond[edgeOffset + edge]
                            * deltaB * edgeDepth;
                    }
                    CompatibleHorizontalOperatorsV2.ComputeDivergence(Mesh, edgeScratch, cellScratch);
                    for (int column = 0; column < Mesh.CellCount; column++)
                    {
                        HorizontalLayerMassDivergencePascalsPerSecond[cellOffset + column] = cellScratch[column];
                    }
                }
            }

            if (options.EvolveSurfacePressure)
            {
                DiagnoseSurfaceAndVerticalMassFlux(surfacePressureTendency);
            }

            if (options.TransportPotentialTemperature)
            {
                ComputePotentialTemperatureContentTendency(state, thetaContentTendency);
            }
            else
            {
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    float deltaB = VerticalCoordinate.LayerDeltaB[layer];
                    int offset = layer * Mesh.CellCount;
                    for (int column = 0; column < Mesh.CellCount; column++)
                    {
                        thetaContentTendency[offset + column] = deltaB
                            * state.PotentialTemperatureKelvin[offset + column]
                            * surfacePressureTendency[column];
                    }
                }
            }

            if (vectorInvariant) AddVectorInvariantHeating(state, thetaContentTendency);

            if (options.TransportHorizontalMomentum && !vectorInvariant)
            {
                AddHorizontalMomentumTransport(state, windTendency);
            }

            if (options.TransportVerticalMomentum && options.EvolveSurfacePressure)
            {
                AddVerticalMomentumTransport(state, windTendency);
            }
        }

        partial void TryVectorInvariantMomentum(GlobalAtmosphereV2State state, float[] windTendency, ref bool handled);

        partial void AddVectorInvariantHeating(GlobalAtmosphereV2State state, float[] thetaContentTendency);

        private void DiagnoseSurfaceAndVerticalMassFlux(float[] surfacePressureTendency)
        {
            for (int column = 0; column < Mesh.CellCount; column++)
            {
                float totalDivergence = 0f;
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    totalDivergence += HorizontalLayerMassDivergencePascalsPerSecond[
                        layer * Mesh.CellCount + column];
                }
                surfacePressureTendency[column] = -totalDivergence;

                float verticalFlux = 0f;
                VerticalMassFluxPascalsPerSecond[column] = 0f;
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    verticalFlux -= VerticalCoordinate.LayerDeltaB[layer] * surfacePressureTendency[column]
                        + HorizontalLayerMassDivergencePascalsPerSecond[layer * Mesh.CellCount + column];
                    VerticalMassFluxPascalsPerSecond[(layer + 1) * Mesh.CellCount + column] = verticalFlux;
                }
            }
        }

        private void ComputePotentialTemperatureContentTendency(
            GlobalAtmosphereV2State state,
            float[] thetaContentTendency)
        {
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int cellOffset = layer * Mesh.CellCount;
                int edgeOffset = layer * Mesh.EdgeCount;
                float deltaB = VerticalCoordinate.LayerDeltaB[layer];
                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    int a = Mesh.EdgeCellA[edge];
                    int b = Mesh.EdgeCellB[edge];
                    float wind = state.EdgeNormalWindMetersPerSecond[edgeOffset + edge];
                    float edgeDepth = 0.5f * (pressureDepthPascals[a] + pressureDepthPascals[b]);
                    float upwindTheta = monotoneTransport.ReconstructAtEdge(
                        state.PotentialTemperatureKelvin,
                        cellOffset,
                        edge,
                        wind >= 0f);
                    edgeScratch[edge] = wind * deltaB * edgeDepth * upwindTheta;
                }
                CompatibleHorizontalOperatorsV2.ComputeDivergence(Mesh, edgeScratch, cellScratch);
                for (int column = 0; column < Mesh.CellCount; column++)
                {
                    thetaContentTendency[cellOffset + column] = -cellScratch[column];
                }
            }
            for (int column = 0; column < Mesh.CellCount; column++)
            {
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    float upperFlux = VerticalThetaFlux(state, column, layer);
                    float lowerFlux = VerticalThetaFlux(state, column, layer + 1);
                    thetaContentTendency[layer * Mesh.CellCount + column] -= lowerFlux - upperFlux;
                }
            }
        }

        private float VerticalThetaFlux(GlobalAtmosphereV2State state, int column, int interfaceIndex)
        {
            if (interfaceIndex <= 0 || interfaceIndex >= GlobalAtmosphereV2Constants.LayerCount)
            {
                return 0f;
            }
            float flux = VerticalMassFluxPascalsPerSecond[interfaceIndex * Mesh.CellCount + column];
            int donorLayer = flux >= 0f ? interfaceIndex - 1 : interfaceIndex;
            float reconstructed = MonotoneTransportV2.ReconstructVertical(
                state.PotentialTemperatureKelvin,
                column,
                Mesh.CellCount,
                donorLayer,
                flux >= 0f);
            return flux * reconstructed;
        }

        private void AddHorizontalMomentumTransport(
            GlobalAtmosphereV2State state,
            float[] windTendency)
        {
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int cellOffset = layer * Mesh.CellCount;
                int edgeOffset = layer * Mesh.EdgeCount;
                ReconstructCellVector(state.EdgeNormalWindMetersPerSecond, edgeOffset);
                ComputeHorizontalMomentumComponent(
                    state,
                    layer,
                    cellWindX,
                    cellAccelerationX);
                ComputeHorizontalMomentumComponent(
                    state,
                    layer,
                    cellWindY,
                    cellAccelerationY);
                ComputeHorizontalMomentumComponent(
                    state,
                    layer,
                    cellWindZ,
                    cellAccelerationZ);

                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    int a = Mesh.EdgeCellA[edge];
                    int b = Mesh.EdgeCellB[edge];
                    float accelerationX = 0.5f * (cellAccelerationX[a] + cellAccelerationX[b]);
                    float accelerationY = 0.5f * (cellAccelerationY[a] + cellAccelerationY[b]);
                    float accelerationZ = 0.5f * (cellAccelerationZ[a] + cellAccelerationZ[b]);
                    windTendency[edgeOffset + edge] += accelerationX * Mesh.EdgeNormalX[edge]
                        + accelerationY * Mesh.EdgeNormalY[edge]
                        + accelerationZ * Mesh.EdgeNormalZ[edge];
                }
            }
        }

        private void ComputeHorizontalMomentumComponent(
            GlobalAtmosphereV2State state,
            int layer,
            float[] cellVelocityComponent,
            float[] acceleration)
        {
            int cellOffset = layer * Mesh.CellCount;
            int edgeOffset = layer * Mesh.EdgeCount;
            float deltaB = VerticalCoordinate.LayerDeltaB[layer];
            for (int edge = 0; edge < Mesh.EdgeCount; edge++)
            {
                int a = Mesh.EdgeCellA[edge];
                int b = Mesh.EdgeCellB[edge];
                float wind = state.EdgeNormalWindMetersPerSecond[edgeOffset + edge];
                float edgeDepth = 0.5f * (pressureDepthPascals[a] + pressureDepthPascals[b]);
                float transportedVelocity = monotoneTransport.ReconstructAtEdge(
                    cellVelocityComponent,
                    0,
                    edge,
                    wind >= 0f);
                edgeScratch[edge] = wind * deltaB * edgeDepth * transportedVelocity;
            }

            CompatibleHorizontalOperatorsV2.ComputeDivergence(Mesh, edgeScratch, cellScratch);
            for (int column = 0; column < Mesh.CellCount; column++)
            {
                float layerPressureMass = deltaB * pressureDepthPascals[column];
                float massDivergence = HorizontalLayerMassDivergencePascalsPerSecond[
                    cellOffset + column];
                acceleration[column] = (-cellScratch[column]
                    + cellVelocityComponent[column] * massDivergence)
                    / Math.Max(1f, layerPressureMass);
            }
        }

        private void AddVerticalMomentumTransport(GlobalAtmosphereV2State state, float[] windTendency)
        {
            for (int edge = 0; edge < Mesh.EdgeCount; edge++)
            {
                int a = Mesh.EdgeCellA[edge];
                int b = Mesh.EdgeCellB[edge];
                float edgeDepth = 0.5f * (pressureDepthPascals[a] + pressureDepthPascals[b]);
                for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
                {
                    float upperW = EdgeVerticalFlux(a, b, layer);
                    float lowerW = EdgeVerticalFlux(a, b, layer + 1);
                    float upperMomentumFlux = VerticalWindFlux(state, edge, layer, upperW);
                    float lowerMomentumFlux = VerticalWindFlux(state, edge, layer + 1, lowerW);
                    float wind = state.EdgeNormalWindMetersPerSecond[layer * Mesh.EdgeCount + edge];
                    float layerPressureMass = VerticalCoordinate.LayerDeltaB[layer] * edgeDepth;
                    windTendency[layer * Mesh.EdgeCount + edge] +=
                        (-lowerMomentumFlux + upperMomentumFlux + wind * (lowerW - upperW))
                        / Math.Max(1f, layerPressureMass);
                }
            }
        }

        private float EdgeVerticalFlux(int cellA, int cellB, int interfaceIndex)
        {
            if (interfaceIndex <= 0 || interfaceIndex >= GlobalAtmosphereV2Constants.LayerCount)
            {
                return 0f;
            }
            int offset = interfaceIndex * Mesh.CellCount;
            return 0.5f * (VerticalMassFluxPascalsPerSecond[offset + cellA]
                + VerticalMassFluxPascalsPerSecond[offset + cellB]);
        }

        private float VerticalWindFlux(
            GlobalAtmosphereV2State state,
            int edge,
            int interfaceIndex,
            float verticalFlux)
        {
            if (interfaceIndex <= 0 || interfaceIndex >= GlobalAtmosphereV2Constants.LayerCount)
            {
                return 0f;
            }
            int donorLayer = verticalFlux >= 0f ? interfaceIndex - 1 : interfaceIndex;
            float reconstructed = MonotoneTransportV2.ReconstructVertical(
                state.EdgeNormalWindMetersPerSecond,
                edge,
                Mesh.EdgeCount,
                donorLayer,
                verticalFlux >= 0f);
            return verticalFlux * reconstructed;
        }

        private void InitializeGeostrophicWindFromHydrostaticPressure()
        {
            for (int column = 0; column < Mesh.CellCount; column++)
            {
                pressureDepthPascals[column] = State.SurfacePressurePascals[column]
                    - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            }
            CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(Mesh, pressureDepthPascals, pressureDepthGradient);
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int cellOffset = layer * Mesh.CellCount;
                int edgeOffset = layer * Mesh.EdgeCount;
                CopyLayerToScratch(LayerGeopotentialSquareMetersPerSecondSquared, cellOffset, cellScratch);
                CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(Mesh, cellScratch, edgeScratch);
                float centerB = VerticalCoordinate.LayerCenterB[layer];
                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    int a = Mesh.EdgeCellA[edge];
                    int b = Mesh.EdgeCellB[edge];
                    float alpha = 0.5f * GlobalAtmosphereV2Constants.GasConstantDryAir
                        * (LayerTemperatureKelvin[cellOffset + a] / LayerCenterPressurePascals[cellOffset + a]
                            + LayerTemperatureKelvin[cellOffset + b] / LayerCenterPressurePascals[cellOffset + b]);
                    edgeScratch[edge] = -edgeScratch[edge] - alpha * centerB * pressureDepthGradient[edge];
                }
                ReconstructCellVector(edgeScratch, 0);
                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    int a = Mesh.EdgeCellA[edge];
                    int b = Mesh.EdgeCellB[edge];
                    Vector3 midpoint = EdgeMidpoint(edge);
                    float f = CoriolisParameter(Mathf.Asin(Mathf.Clamp(midpoint.y, -1f, 1f)));
                    Vector3 pressureAcceleration = new Vector3(
                        0.5f * (cellWindX[a] + cellWindX[b]),
                        0.5f * (cellWindY[a] + cellWindY[b]),
                        0.5f * (cellWindZ[a] + cellWindZ[b]));
                    pressureAcceleration -= Vector3.Dot(pressureAcceleration, midpoint) * midpoint;
                    Vector3 geostrophic = Vector3.Cross(midpoint, pressureAcceleration)
                        * RegularizedGeostrophicInverse(f);
                    State.EdgeNormalWindMetersPerSecond[edgeOffset + edge] = Mathf.Clamp(
                        Vector3.Dot(geostrophic, EdgeNormal(edge)), -120f, 120f);
                }
            }
        }

        internal static float RegularizedGeostrophicInverse(float coriolis)
        {
            float transition = 2f * GlobalAtmosphereV2Constants.EarthRotationRadiansPerSecond
                * Mathf.Sin(15f * Mathf.Deg2Rad);
            return coriolis / (coriolis * coriolis + transition * transition);
        }

        private void ProjectAllLayerWindsDivergenceFree(
            int maximumIterations,
            double relativeTolerance)
        {
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                int edgeOffset = layer * Mesh.EdgeCount;
                Array.Copy(
                    State.EdgeNormalWindMetersPerSecond,
                    edgeOffset,
                    edgeScratch,
                    0,
                    Mesh.EdgeCount);
                CompatibleHorizontalOperatorsV2.ComputeDivergence(Mesh, edgeScratch, cellScratch);
                Array.Clear(projectionSolution, 0, projectionSolution.Length);
                for (int cell = 0; cell < Mesh.CellCount; cell++)
                {
                    projectionResidual[cell] = -cellScratch[cell];
                }
                RemoveAreaWeightedMean(projectionResidual);
                Array.Copy(projectionResidual, projectionDirection, projectionResidual.Length);

                double residualNorm = AreaWeightedDot(projectionResidual, projectionResidual);
                double toleranceSquared = Math.Max(
                    1e-30,
                    residualNorm * relativeTolerance * relativeTolerance);
                for (int iteration = 0;
                    iteration < maximumIterations && residualNorm > toleranceSquared;
                    iteration++)
                {
                    ApplyNegativeLaplacian(projectionDirection, projectionOperatorDirection);
                    double denominator = AreaWeightedDot(
                        projectionDirection,
                        projectionOperatorDirection);
                    if (Math.Abs(denominator) <= 1e-30)
                    {
                        break;
                    }

                    double alpha = residualNorm / denominator;
                    for (int cell = 0; cell < Mesh.CellCount; cell++)
                    {
                        projectionSolution[cell] += (float)(alpha * projectionDirection[cell]);
                        projectionResidual[cell] -= (float)(alpha * projectionOperatorDirection[cell]);
                    }
                    RemoveAreaWeightedMean(projectionSolution);
                    RemoveAreaWeightedMean(projectionResidual);

                    double nextResidualNorm = AreaWeightedDot(projectionResidual, projectionResidual);
                    double beta = nextResidualNorm / Math.Max(1e-30, residualNorm);
                    for (int cell = 0; cell < Mesh.CellCount; cell++)
                    {
                        projectionDirection[cell] = projectionResidual[cell]
                            + (float)(beta * projectionDirection[cell]);
                    }
                    residualNorm = nextResidualNorm;
                }

                CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(
                    Mesh,
                    projectionSolution,
                    edgeScratch);
                for (int edge = 0; edge < Mesh.EdgeCount; edge++)
                {
                    State.EdgeNormalWindMetersPerSecond[edgeOffset + edge] -= edgeScratch[edge];
                }
            }
        }

        private void ApplyNegativeLaplacian(float[] scalar, float[] output)
        {
            CompatibleHorizontalOperatorsV2.ComputeEdgeGradient(Mesh, scalar, edgeScratch);
            CompatibleHorizontalOperatorsV2.ComputeDivergence(Mesh, edgeScratch, output);
            for (int cell = 0; cell < output.Length; cell++)
            {
                output[cell] = -output[cell];
            }
        }

        private double AreaWeightedDot(float[] first, float[] second)
        {
            double sum = 0.0;
            for (int cell = 0; cell < Mesh.CellCount; cell++)
            {
                sum += Mesh.CellAreaSquareMeters[cell] * first[cell] * second[cell];
            }
            return sum;
        }

        private void RemoveAreaWeightedMean(float[] values)
        {
            double sum = 0.0;
            double area = 0.0;
            for (int cell = 0; cell < Mesh.CellCount; cell++)
            {
                sum += Mesh.CellAreaSquareMeters[cell] * values[cell];
                area += Mesh.CellAreaSquareMeters[cell];
            }

            float mean = (float)(sum / Math.Max(1.0, area));
            for (int cell = 0; cell < Mesh.CellCount; cell++)
            {
                values[cell] -= mean;
            }
        }

        private void ComputeCoriolisAcceleration(
            float[] edgeWind,
            float[] surfacePressure,
            int windOffset,
            float[] output,
            int outputOffset)
        {
            ReconstructCellVector(edgeWind, windOffset);
            V2Parallel.For(Mesh.EdgeCount, edge =>
            {
                int a = Mesh.EdgeCellA[edge];
                int b = Mesh.EdgeCellB[edge];
                Vector3 midpoint = EdgeMidpoint(edge);
                Vector3 velocity = new Vector3(
                    0.5f * (cellWindX[a] + cellWindX[b]),
                    0.5f * (cellWindY[a] + cellWindY[b]),
                    0.5f * (cellWindZ[a] + cellWindZ[b]));
                velocity -= Vector3.Dot(velocity, midpoint) * midpoint;
                float coriolis = CoriolisParameter(Mathf.Asin(Mathf.Clamp(midpoint.y, -1f, 1f)));
                output[outputOffset + edge] = Vector3.Dot(
                    coriolis * Vector3.Cross(midpoint, velocity), EdgeNormal(edge));
            });
        }

        private void ReconstructCellVector(float[] edgeValues, int edgeOffset)
        {
            V2Parallel.For(Mesh.CellCount, cell =>
            {
                Vector3 center = CellVector(cell);
                Vector3 east = LocalEast(center);
                Vector3 north = Vector3.Cross(east, center).normalized;
                double xx = 0.0;
                double xy = 0.0;
                double yy = 0.0;
                double bx = 0.0;
                double by = 0.0;
                int start = Mesh.CellEdgeOffsets[cell];
                int end = Mesh.CellEdgeOffsets[cell + 1];
                for (int slot = start; slot < end; slot++)
                {
                    int edge = Mesh.CellEdgeIds[slot];
                    Vector3 normal = EdgeNormal(edge);
                    normal -= Vector3.Dot(normal, center) * center;
                    normal.Normalize();
                    double x = Vector3.Dot(normal, east);
                    double y = Vector3.Dot(normal, north);
                    double observation = edgeValues[edgeOffset + edge];
                    xx += x * x;
                    xy += x * y;
                    yy += y * y;
                    bx += x * observation;
                    by += y * observation;
                }
                double determinant = xx * yy - xy * xy;
                double localEast = 0.0;
                double localNorth = 0.0;
                if (Math.Abs(determinant) > 1e-12)
                {
                    localEast = (yy * bx - xy * by) / determinant;
                    localNorth = (xx * by - xy * bx) / determinant;
                }
                Vector3 value = east * (float)localEast + north * (float)localNorth;
                cellWindX[cell] = value.x;
                cellWindY[cell] = value.y;
                cellWindZ[cell] = value.z;
            });
        }

        private static void CopyLayerToScratch(float[] source, int offset, float[] target)
        {
            Array.Copy(source, offset, target, 0, target.Length);
        }

        private static float ValidatePressureDepth(float surfacePressure)
        {
            float depth = surfacePressure - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            if (float.IsNaN(depth) || float.IsInfinity(depth) || depth <= MinimumPressureDepthPascals)
            {
                throw new InvalidOperationException(
                    "V2-B column pressure lost positivity; reduce the internal timestep.");
            }
            return depth;
        }

        private static float ValidatePotentialTemperature(float theta)
        {
            if (float.IsNaN(theta) || float.IsInfinity(theta) || theta <= 0f)
            {
                throw new InvalidOperationException(
                    "V2-B conservative thermal transport produced nonphysical potential temperature.");
            }
            return theta;
        }

        private double LayerCellMassKilograms(int column, int layer)
        {
            double pressureDepth = (double)State.SurfacePressurePascals[column]
                - GlobalAtmosphereV2Constants.ModelTopPressurePascals;
            return (double)Mesh.CellAreaSquareMeters[column]
                * VerticalCoordinate.LayerDeltaB[layer]
                * pressureDepth
                / GlobalAtmosphereV2Constants.GravityMetersPerSecondSquared;
        }

        private Vector3 CellVector(int cell)
        {
            return new Vector3(Mesh.CellCenterX[cell], Mesh.CellCenterY[cell], Mesh.CellCenterZ[cell]);
        }

        private Vector3 EdgeMidpoint(int edge)
        {
            Vector3 midpoint = CellVector(Mesh.EdgeCellA[edge]) + CellVector(Mesh.EdgeCellB[edge]);
            midpoint.Normalize();
            return midpoint;
        }

        private Vector3 EdgeNormal(int edge)
        {
            return new Vector3(Mesh.EdgeNormalX[edge], Mesh.EdgeNormalY[edge], Mesh.EdgeNormalZ[edge]);
        }

        private static Vector3 LocalEast(Vector3 radial)
        {
            Vector3 east = new Vector3(-radial.z, 0f, radial.x);
            return east.sqrMagnitude > 1e-12f ? east.normalized : Vector3.right;
        }

        private static float CoriolisParameter(float latitudeRadians)
        {
            return 2f * GlobalAtmosphereV2Constants.EarthRotationRadiansPerSecond * Mathf.Sin(latitudeRadians);
        }

        private static float Bell(float value, float center, float halfWidth)
        {
            float t = Mathf.Abs(value - center) / Math.Max(0.001f, halfWidth);
            return Mathf.Clamp01(1f - t * t);
        }
    }
}
