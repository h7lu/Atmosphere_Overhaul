using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;

namespace AtmosphereOverhaul.Patches
{
    [HarmonyPatch]
    internal static class LandmarkDef_IsValidRotatableNeighbour_SeaIcePatch
    {
        private static MethodInfo targetMethod;
        private static int toCoastValue = -1;
        private static int awayFromCoastValue = -1;

        private static bool Prepare()
        {
            Type landmarkDefType = AccessTools.TypeByName("RimWorld.LandmarkDef");
            if (landmarkDefType == null) return false;

            MethodInfo[] methods = landmarkDefType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != "IsValidRotatableNeighbour" || m.ReturnType != typeof(bool)) continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 2 || p[0].ParameterType != typeof(BiomeDef) || !p[1].ParameterType.IsEnum) continue;

                Type modeType = p[1].ParameterType;
                try
                {
                    toCoastValue = Convert.ToInt32(Enum.Parse(modeType, "ToCoast"));
                    awayFromCoastValue = Convert.ToInt32(Enum.Parse(modeType, "AwayFromCoast"));
                }
                catch
                {
                    continue;
                }

                targetMethod = m;
                return true;
            }

            return false;
        }

        private static MethodBase TargetMethod()
        {
            return targetMethod;
        }

        private static void Postfix(BiomeDef __0, object __1, ref bool __result)
        {
            if (__0 == null || __1 == null || __0 != BiomeDefOf.SeaIce) return;
            int mode = Convert.ToInt32(__1);
            if (mode == awayFromCoastValue) __result = true;
            else if (mode == toCoastValue) __result = false;
        }
    }
}
