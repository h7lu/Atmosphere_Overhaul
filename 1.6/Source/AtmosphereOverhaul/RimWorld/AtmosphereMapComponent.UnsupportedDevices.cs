#if RW17
using System.Collections.Generic;
using AtmosphereOverhaul.Buildings;
using AtmosphereOverhaul.Simulation;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    // On a map where GeneralDuct
    // Recovery runs, is requested or is restoring, the player cannot place,
    // install or reinstall an AO device that Recovery does not support yet.
    // Devices that already stand on the map keep the existing admission
    // refusal. Remove a device from this list when its stage passes.
    internal static class RecoveryUnsupportedDevices
    {
        internal static readonly HashSet<string> DefNames = new HashSet<string>
        {
            // Stage 2: standalone and wall fans.
            "AO_IndustrialBlower", "AO_HouseholdFan", "AO_WindUpFan", "AO_ArchotechWindProducer", "AO_WallFan",
            // Stage 2: humidity devices.
            "AO_Humidifier", "AO_Dehumidifier",
            // Stage 2: signed point volumes.
            "AO_AirCompressor", "AO_PsaSeparationUnit", "AO_GasReleaseSpot",
            // Stage 3: wall grilles and hidden ducts.
            "AO_WallVentGrille", "AO_HiddenVentDuct",
            // Stage 4: sky boundary, shafts, jets and the ground channel.
            "AO_RoofVentCowl", "AO_VentilationShaft", "AO_Turbojet", "AO_HeatedFloorMat",
        };

        // Other mods' buildings that AO turns into point-volume pumps
        // (for example Odyssey's oxygen pump) belong with stage 2.
        internal static bool Unsupported(BuildableDef def)
        {
            var thing = def as ThingDef;
            return thing != null && (DefNames.Contains(thing.defName) || thing.HasComp(typeof(CompGasPump)));
        }

        // Null when placing def on map is allowed.
        internal static string PendingRefusal(IDictionary<string, int> counts)
        {
            if (counts == null || counts.Count == 0) return null;
            var parts = new List<string>();
            foreach (var pair in counts) parts.Add(pair.Value == 1 ? pair.Key : pair.Key + " x" + pair.Value);
            return "Unsupported devices are waiting to be built or installed: " + string.Join(", ", parts) +
                ". Cancel them, or build them while the map stays on Legacy.";
        }

        internal static string PlacementRefusal(BuildableDef def, Map map)
        {
            if (map == null || !Unsupported(def)) return null;
            var component = map.GetComponent<AtmosphereMapComponent>();
            if (component == null || !component.RecoveryOwnsDucts) return null;
            return "AO_RecoveryUnsupportedDevice".Translate(def.LabelCap).Resolve();
        }
    }

    public sealed partial class AtmosphereMapComponent
    {
        // Unsupported devices still waiting as blueprints, frames
        // or install blueprints. Null when there are none.
        private string PendingUnsupportedConstruction()
        {
            var counts = new SortedDictionary<string, int>();
            foreach (var group in new[] { ThingRequestGroup.Blueprint, ThingRequestGroup.BuildingFrame })
                foreach (Thing thing in map.listerThings.ThingsInGroup(group))
                {
                    var def = thing.def.entityDefToBuild;
                    if (def == null || !RecoveryUnsupportedDevices.Unsupported(def)) continue;
                    string label = def.label ?? def.defName;
                    counts.TryGetValue(label, out int n);
                    counts[label] = n + 1;
                }
            return RecoveryUnsupportedDevices.PendingRefusal(counts);
        }

        // GeneralDuct Recovery runs, waits for its first boundary or restores.
        internal bool RecoveryOwnsDucts =>
            (recovery != null && boundedMapKind == AffineCycleAdmission.MapKind.GeneralDuct) ||
            requestedRecovery?.Kind == AffineCycleAdmission.MapKind.GeneralDuct || recoveryLoadPending ||
            recoveryReentry != null; // Legacy only until the re-entry request
    }
}

namespace AtmosphereOverhaul.Patches
{
    // Build, copy and install designators all ask this before a blueprint exists.
    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.CanPlaceBlueprintAt))]
    public static class RecoveryUnsupportedPlacementPatch
    {
        public static void Postfix(ref AcceptanceReport __result, BuildableDef entDef, Map map)
        {
            if (!__result.Accepted) return;
            string refusal = AtmosphereOverhaul.RimWorld.RecoveryUnsupportedDevices.PlacementRefusal(entDef, map);
            if (refusal != null) __result = new AcceptanceReport(refusal);
        }
    }
}
#endif
