namespace AtmosphereOverhaul.Simulation.Global.V2
{
    internal sealed class HybridPressureCoordinateV2
    {
        public readonly float[] InterfaceA;
        public readonly float[] InterfaceB;
        public readonly float[] LayerCenterB;
        public readonly float[] LayerDeltaB;

        public HybridPressureCoordinateV2(float[] interfaceA, float[] interfaceB)
        {
            if (interfaceA == null || interfaceB == null
                || interfaceA.Length != GlobalAtmosphereV2Constants.InterfaceCount
                || interfaceB.Length != GlobalAtmosphereV2Constants.InterfaceCount)
            {
                throw new ArgumentException("V2 hybrid coordinates require exactly 11 A and B interface coefficients.");
            }

            InterfaceA = (float[])interfaceA.Clone();
            InterfaceB = (float[])interfaceB.Clone();
            LayerCenterB = new float[GlobalAtmosphereV2Constants.LayerCount];
            LayerDeltaB = new float[GlobalAtmosphereV2Constants.LayerCount];
            Validate();
            for (int layer = 0; layer < GlobalAtmosphereV2Constants.LayerCount; layer++)
            {
                LayerCenterB[layer] = 0.5f * (InterfaceB[layer] + InterfaceB[layer + 1]);
                LayerDeltaB[layer] = InterfaceB[layer + 1] - InterfaceB[layer];
            }
        }

        public static HybridPressureCoordinateV2 CreateInitialFixedTop()
        {
            float[] interfaceA = new float[GlobalAtmosphereV2Constants.InterfaceCount];
            for (int index = 0; index < interfaceA.Length; index++)
            {
                interfaceA[index] = GlobalAtmosphereV2Constants.ModelTopPressurePascals
                    * (1f - GlobalAtmosphereV2Constants.InitialInterfaceB[index]);
            }

            return new HybridPressureCoordinateV2(
                interfaceA,
                GlobalAtmosphereV2Constants.InitialInterfaceB);
        }

        public float InterfacePressurePascals(int interfaceIndex, float surfacePressurePascals)
        {
            return InterfaceA[interfaceIndex] + InterfaceB[interfaceIndex] * surfacePressurePascals;
        }

        public float LayerCenterPressurePascals(int layerIndex, float surfacePressurePascals)
        {
            return 0.5f * (
                InterfacePressurePascals(layerIndex, surfacePressurePascals)
                + InterfacePressurePascals(layerIndex + 1, surfacePressurePascals));
        }

        private void Validate()
        {
            float previousAtReference = 0f;
            float previousB = -1f;
            for (int interfaceIndex = 0; interfaceIndex < InterfaceA.Length; interfaceIndex++)
            {
                float pressure = InterfacePressurePascals(
                    interfaceIndex,
                    GlobalAtmosphereV2Constants.StandardPressurePascals);
                if (pressure <= 0f || pressure <= previousAtReference
                    || InterfaceB[interfaceIndex] < 0f || InterfaceB[interfaceIndex] > 1f
                    || InterfaceB[interfaceIndex] <= previousB)
                {
                    throw new ArgumentException("V2 interfaces must increase strictly from the fixed top to the surface.");
                }

                previousAtReference = pressure;
                previousB = InterfaceB[interfaceIndex];
            }

            if (Math.Abs(InterfaceB[0]) > 1e-6f
                || Math.Abs(InterfaceB[InterfaceB.Length - 1] - 1f) > 1e-6f)
            {
                throw new ArgumentException("V2 B coordinates must span exactly zero to one.");
            }
        }
    }
}
