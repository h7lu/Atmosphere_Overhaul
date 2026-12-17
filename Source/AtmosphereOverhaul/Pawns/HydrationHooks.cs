using System;
using Verse;
using Verse.AI;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AtmosphereOverhaul.DBH")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AtmosphereOverhaul.CE")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AtmosphereOverhaul.DCH")]

namespace AtmosphereOverhaul.Pawns
{
    public static class HydrationHooks
    {
        public static Func<Pawn, Need_Hydration, Job> DrinkJob;

        public static Func<Pawn, Need_Hydration, Job> ColonyDrinkJob;

        public static Action<Pawn, IntVec3> DrankFromCell;

        public static Action<Pawn, Thing> DrankUnits;

        public static Action<Thing, Map, IntVec3, Thing> WaterMade;

        public static Action<Thing> CondensateMade;

        public static Func<Pawn, Thing, int, int> DrawFromSource;

        public static Func<Pawn, IntVec3, float, Thing> FindFetchSource;

        public static Func<Thing, float, float> PipeWaterOut;

        public static Func<Thing, float> PipeWaterKg;
        public static Action<Thing, float> DrawPipeWater;

        public static Func<Thing, float> TankKg;
        public static Action<Thing, float> SetTankKg;

        public static bool FetchSpotAnywhere;
    }
}
