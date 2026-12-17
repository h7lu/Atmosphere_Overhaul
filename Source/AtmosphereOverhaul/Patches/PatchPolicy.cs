namespace AtmosphereOverhaul.Patches
{
    internal static class PatchPolicy
    {
        public static bool TemperatureGettersAsPostfix;

        public static bool RoomGetterAsPostfix = true;

        public static bool SolarGettersAsPostfix = true;

        public static bool CountCalls;
        public static long CallsGet, CallsTry, CallsDirect, CallsRoom;
    }
}
