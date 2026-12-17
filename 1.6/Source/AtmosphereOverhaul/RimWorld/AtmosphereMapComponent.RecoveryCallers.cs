#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed partial class AtmosphereMapComponent
    {
        private static bool HasRecoveryOwner()
        {
            if (Current.Game == null) return false;
            foreach (var map in Find.Maps)
            {
                var owner = map.GetComponent<AtmosphereMapComponent>();
                if (owner?.recovery != null || owner?.recoveryLoadPending == true) return true;
            }
            return false;
        }

        // One queued action, one SaveGame invocation, one publication. A
        // previous save on the same tick cannot satisfy this request.
        private sealed class RecoveryRequest
        {
            [ThreadStatic] internal static RecoveryRequest Active;
            private readonly Game game = Current.Game;
            private readonly int tick = CurrentGameTick;
            private readonly string name = Find.GameInfo.permadeathModeUniqueName;
            private readonly bool rename;
            private readonly AtmosphereMapComponent[] owners = Find.Maps
                .Select(m => m.GetComponent<AtmosphereMapComponent>()).ToArray();
            private bool used, entered, published;
            private string destination;

            internal RecoveryRequest(bool rename) { this.rename = rename; }

            private void Check()
            {
                if (Current.Game != game || CurrentGameTick != tick || !Find.GameInfo.permadeathMode ||
                    Find.Maps.Count != owners.Length || !HasRecoveryOwner() ||
                    owners.Any(o => o == null || !Find.Maps.Contains(o.map) ||
                        o.map.GetComponent<AtmosphereMapComponent>() != o))
                    throw new InvalidOperationException("Changed recovery save request.");
            }

            internal void Enter(string file)
            {
                Check();
                if (entered || file != Find.GameInfo.permadeathModeUniqueName ||
                    (!rename && file != name) || (rename && SameSavePath(file, name)))
                    throw new InvalidOperationException("Unexpected recovery save destination.");
                destination = file;
                entered = true;
            }

            internal void Confirm()
            {
                if (!entered || published) throw new InvalidOperationException("Unexpected recovery receipt.");
                published = true;
            }

            private static bool SameSavePath(string first, string second) =>
                string.Equals(Path.GetFullPath(GenFilePaths.FilePathForSavedGame(first)),
                    Path.GetFullPath(GenFilePaths.FilePathForSavedGame(second)), StringComparison.OrdinalIgnoreCase);

            internal Action Guard(Action action)
            {
                return () =>
                {
                    if (used || Active != null) throw new InvalidOperationException("Repeated recovery request.");
                    used = true;
                    bool dispatched = false;
                    try
                    {
                        Check();
                        if (Find.GameInfo.permadeathModeUniqueName != name)
                            throw new InvalidOperationException("Changed permadeath owner.");
                        Active = this;
                        dispatched = true;
                        action();
                        if (!published) throw new InvalidOperationException("Missing recovery publication.");
                    }
                    catch (Exception failure)
                    {
                        if (!published && Current.Game == game)
                            ReportSaveFailure(destination ?? name, failure);
                        throw;
                    }
                    finally
                    {
                        Active = null;
                        // The faction naming action changes this name before
                        // DoAutosave and only deletes its old file on return.
                        if (dispatched && rename && !published && Current.Game == game)
                            Find.GameInfo.permadeathModeUniqueName = name;
                    }
                };
            }
        }

        private static void ReportSaveFailure(string file, Exception failure) =>
            Messages.Message("ProblemSavingFile".Translate(file ?? "", failure.Message),
                MessageTypeDefOf.RejectInput, historical: false);

        // Keep the vanilla exit and naming actions intact. SaveGame must
        // throw before they can clear maps, request shutdown or delete a save.
        [HarmonyPatch]
        private static class RecoveryPermadeath
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (var method in AccessTools.GetDeclaredMethods(typeof(LongEventHandler)))
                    if (method.Name == nameof(LongEventHandler.QueueLongEvent) &&
                        method.GetParameters()[0].ParameterType == typeof(Action)) yield return method;
            }

            private static void Prefix(ref Action __0, string textKey, bool doAsynchronously)
            {
                if (doAsynchronously || __0 == null) return;
                var caller = __0.Method.DeclaringType?.DeclaringType;
                if (!(caller == typeof(MainMenuDrawer) && textKey == "SavingLongEvent" ||
                    caller == typeof(NamePlayerFactionDialogUtility) && textKey == "Autosaving")) return;
                if (HasRecoveryOwner() && Find.GameInfo.permadeathMode)
                    __0 = new RecoveryRequest(rename: caller == typeof(NamePlayerFactionDialogUtility)).Guard(__0);
            }
        }
    }
}
#endif
