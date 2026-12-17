
#if AO_ROOM_TEMPERATURE_WRITE_BRIDGE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using AtmosphereOverhaul.RimWorld;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace AtmosphereOverhaul.Patches
{

    [StaticConstructorOnStartup]
    internal static class RoomTemperatureWriteBridge
    {
        private static readonly MethodInfo RoomSetter = AccessTools.PropertySetter(typeof(Room), nameof(Room.Temperature));
        private static readonly MethodInfo TrackerSetter = AccessTools.PropertySetter(typeof(RoomTempTracker), nameof(RoomTempTracker.Temperature));
        private static readonly MethodInfo WriteRoomMethod = AccessTools.Method(typeof(RoomTemperatureWriteBridge), nameof(WriteRoom), new[] { typeof(Room), typeof(float), typeof(object) });
        private static readonly MethodInfo WriteTrackerMethod = AccessTools.Method(typeof(RoomTemperatureWriteBridge), nameof(WriteTracker));
        private static readonly AccessTools.FieldRef<RoomTempTracker, Room> TrackerRoom = AccessTools.FieldRefAccess<RoomTempTracker, Room>("room");
        private static readonly byte[] Needle = Encoding.ASCII.GetBytes("set_Temperature");

        static RoomTemperatureWriteBridge()
        {

            LongEventHandler.ExecuteWhenFinished(Scan);
        }

        private static void Scan()
        {
            Harmony harmony = AtmosphereOverhaulMod.Harmony;
            if (harmony == null || RoomSetter == null) return;
            int patched = 0, assemblies = 0;
            var names = new List<string>();
            var started = System.Diagnostics.Stopwatch.StartNew();
            foreach (ModContentPack mod in LoadedModManager.RunningModsListForReading)
            {
                if (mod.IsCoreMod || mod.IsOfficialMod || mod.assemblies == null) continue;
                foreach (Assembly assembly in mod.assemblies.loadedAssemblies)
                {
                    string name = assembly.GetName().Name;
                    if (name.StartsWith("AtmosphereOverhaul") || name == "0Harmony" || !MentionsSetter(assembly)) continue;
                    assemblies++;
                    int before = patched;
                    foreach (Type type in SafeTypes(assembly))
                    {
                        if (!(typeof(Thing).IsAssignableFrom(type) || typeof(ThingComp).IsAssignableFrom(type)) || type.ContainsGenericParameters) continue;
                        foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        {
                            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
                            try
                            {
                                if (!CallsSetter(method) || AlreadyPatched(method)) continue;
                                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(RoomTemperatureWriteBridge), nameof(Transpiler)));
                                patched++;
                                if (Prefs.DevMode) Log.Message("[AtmosphereOverhaul] Room temperature write bridged: " + type.FullName + "." + method.Name);
                            }
                            catch (Exception e)
                            {
                                Log.Warning("[AtmosphereOverhaul] Could not bridge " + type.FullName + "." + method.Name + ": " + e.Message);
                            }
                        }
                    }
                    if (patched > before) names.Add(mod.Name + " (" + (patched - before) + ")");
                }
            }
            Log.Message("[AtmosphereOverhaul] Room temperature bridge: " + patched + " device methods of other mods now heat and cool our air ("
                + assemblies + " assemblies scanned in " + started.ElapsedMilliseconds + " ms)" + (names.Count > 0 ? ": " + string.Join(", ", names.ToArray()) : "."));
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
            catch { return new Type[0]; }
        }

        private static bool MentionsSetter(Assembly assembly)
        {
            try
            {
                string path = assembly.Location;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return true;
                byte[] data = File.ReadAllBytes(path);
                int last = data.Length - Needle.Length;
                for (int i = 0; i <= last; i++)
                {
                    if (data[i] != Needle[0]) continue;
                    int k = 1;
                    while (k < Needle.Length && data[i + k] == Needle[k]) k++;
                    if (k == Needle.Length) return true;
                }
                return false;
            }
            catch { return true; }
        }

        private static bool CallsSetter(MethodBase method)
        {
            List<CodeInstruction> code = PatchProcessor.GetOriginalInstructions(method);
            for (int i = 0; i < code.Count; i++)
                if (code[i].opcode == OpCodes.Callvirt || code[i].opcode == OpCodes.Call)
                {
                    MethodBase target = code[i].operand as MethodBase;
                    if (target == RoomSetter || target == TrackerSetter) return true;
                }
            return false;
        }

        private static bool AlreadyPatched(MethodBase method)
        {
            HarmonyLib.Patches info = Harmony.GetPatchInfo(method);
            return info != null && (info.Transpilers.Count > 0 || info.Prefixes.Count > 0);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction ins in instructions)
            {
                MethodBase target = (ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call) ? ins.operand as MethodBase : null;
                MethodInfo replacement = target == RoomSetter ? WriteRoomMethod : target == TrackerSetter ? WriteTrackerMethod : null;
                if (replacement == null) { yield return ins; continue; }

                CodeInstruction device = new CodeInstruction(OpCodes.Ldarg_0);
                ins.MoveLabelsTo(device);
                yield return device;
                yield return new CodeInstruction(OpCodes.Call, replacement);
            }
        }

        public static void WriteTracker(RoomTempTracker tracker, float value, object device)
        {
            WriteRoom(tracker != null ? TrackerRoom(tracker) : null, value, device, tracker);
        }

        public static void WriteRoom(Room room, float value, object device)
        {
            WriteRoom(room, value, device, null);
        }

        private static void WriteRoom(Room room, float value, object device, RoomTempTracker tracker)
        {
            if (room == null) { if (tracker != null) tracker.Temperature = value; return; }
            Map map = room.Map;
            AtmosphereMapComponent component = map != null ? AtmosphereComponentCache.Get(map) : null;
            if (component == null || component.Engine == null || room.CellCount <= 0)
            {
                room.Temperature = value;
                return;
            }
            float delta = value - room.Temperature;
            if (float.IsNaN(delta) || Mathf.Abs(delta) < 1e-5f) return;
            component.PushHeat(DeviceCell(device, room, map), delta * room.CellCount);
        }

        private static IntVec3 DeviceCell(object device, Room room, Map map)
        {
            Thing thing = device as Thing;
            if (thing == null && device is ThingComp comp) thing = comp.parent;
            if (thing != null && thing.Spawned && thing.Map == map)
            {
                if (thing.Position.GetRoom(map) == room) return thing.Position;
                foreach (IntVec3 c in GenAdj.CellsAdjacentCardinal(thing))
                    if (c.InBounds(map) && c.GetRoom(map) == room) return c;
            }
            foreach (IntVec3 c in room.Cells) return c;
            return IntVec3.Invalid;
        }
    }
}
#endif
