using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.RimWorld
{
    // The save guards and Harmony patches are source-linked. The detached
    // fixture supplies the colony and the serialization action.
    public sealed partial class AtmosphereMapComponent
    {
        const string CheckpointTag = "aoDuctDelivery", HistoryTag = "aoDuctHistory", IntervalTag = "aoDuctInterval";
        internal static int CurrentGameTick;
        static int reports;
        static void ReportSaveFailure(string file, Exception failure) => reports++;

        internal sealed class RecoveryState { }
        internal sealed class Grid
        {
            internal uint[] Words;
            internal uint GetDirect(int index) => Words[index];
        }
        internal sealed class Cells { internal int NumGridCells; }
        internal sealed class TestMap
        {
            internal int uniqueID;
            internal Grid gasGrid;
            internal Cells cellIndices;
            internal AtmosphereMapComponent Component;
            internal T GetComponent<T>() where T : class => Component as T;
        }

        internal TestMap map;
        internal RecoveryState recovery;
        internal bool recoveryLoadPending;
        internal int settlements, captures;
        internal (string Delivery, string History, string Interval) Snapshot = ("delivery", "history", "interval");
        private Exception ordinaryCycleFailure;
        internal void SettleRecoveryForSave() => settlements++;
        internal (string Delivery, string History, string Interval) CaptureRecoverySnapshot(int tick)
        {
            captures++;
            return Snapshot;
        }

        enum Fault { None, MissingReceipt, DuplicateOwner, WrongMapId, MissingGas, WrongGas, WrongPayload }

        static class RecoverySaveContext
        {
            internal static bool Paused, permadeathMode;
            internal static string permadeathModeUniqueName, Directory;
            internal static object Game = new object();
            internal static List<TestMap> Maps;
            internal static Action Serialize;
            internal static Exception WriterFailure;
            internal static string FilePathForSavedGame(string name) => Path.Combine(Directory, name + ".rws");
        }

        [HarmonyPatch(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame), new[] { typeof(string) })]
        static class DetachedColonyWriter
        {
            // Preserve SaveGame's swallowing of SafeSaver exceptions while
            // exercising the installed stock file operations and serializers.
            [HarmonyPriority(Priority.Last)]
            static bool Prefix(string __0)
            {
                try
                {
                    SafeSaver.Save(RecoverySaveContext.FilePathForSavedGame(__0), "savegame",
                        RecoverySaveContext.Serialize, RecoverySaveContext.permadeathMode);
                }
                catch (Exception ex) { RecoverySaveContext.WriterFailure = ex; }
                return false;
            }
        }

        static void Need(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("RecoverySave: " + label);
        }

        static AtmosphereMapComponent Owner(int id, bool active, uint seed)
        {
            var owner = new AtmosphereMapComponent { recovery = active ? new RecoveryState() : null };
            owner.map = new TestMap
            {
                uniqueID = id,
                gasGrid = new Grid { Words = new[] { seed, seed + 1 } },
                cellIndices = new Cells { NumGridCells = 2 },
                Component = owner
            };
            return owner;
        }

        static void Serialize(Fault fault, Action duringWrite)
        {
            Scribe.EnterNode("game");
            Scribe.EnterNode("maps");
            foreach (var map in RecoverySaveContext.Maps)
            {
                var owner = map.Component;
                bool active = owner.recovery != null;
                Scribe.EnterNode("li");
                Scribe.saver.WriteElement("uniqueID", (active && fault == Fault.WrongMapId ? 42 : map.uniqueID).ToString());
                if (!active || fault != Fault.MissingGas)
                {
                    Scribe.EnterNode("gasGrid");
                    byte[] raw = new byte[map.gasGrid.Words.Length * sizeof(uint)];
                    Buffer.BlockCopy(map.gasGrid.Words, 0, raw, 0, raw.Length);
                    if (active && fault == Fault.WrongGas) raw[1]++;
                    Scribe.saver.WriteElement("gasDensity", Convert.ToBase64String(raw));
                    Scribe.ExitNode();
                }
                Scribe.EnterNode("components");
                Scribe.EnterNode("li");
                Scribe.saver.WriteAttribute("Class", "AtmosphereOverhaul.RimWorld.AtmosphereMapComponent");
                if (active || fault != Fault.MissingReceipt) stockSave?.Write(owner);
                if (active && fault == Fault.WrongPayload)
                    Scribe.saver.WriteElement("aoDuctDelivery", "changed-on-disk");
                Scribe.ExitNode();
                if (active && fault == Fault.DuplicateOwner)
                {
                    Scribe.EnterNode("li");
                    Scribe.saver.WriteAttribute("Class", "AtmosphereOverhaul.RimWorld.AtmosphereMapComponent");
                    Scribe.ExitNode();
                }
                Scribe.ExitNode();
                Scribe.ExitNode();
            }
            duringWrite?.Invoke();
            Scribe.ExitNode();
            Scribe.ExitNode();
        }

        static void Write(string name, Fault fault = Fault.None, Action duringWrite = null)
        {
            RecoverySaveContext.Serialize = () => Serialize(fault, duringWrite);
            GameDataSaveLoader.SaveGame(name);
        }

        static void Failure(string label, Action action, string path, byte[] prior, bool writerFailed = false)
        {
            bool rejected = false;
            RecoverySaveContext.WriterFailure = null;
            try { action(); }
            catch (Exception) { rejected = true; }
            Need(rejected && stockSave == null && RecoveryRequest.Active == null &&
                Scribe.mode == LoadSaveMode.Inactive, label + " propagated and cleared the save scope");
            Need((prior == null ? !File.Exists(path) : File.ReadAllBytes(path).SequenceEqual(prior)),
                label + " preserved the active save");
            if (writerFailed) Need(RecoverySaveContext.WriterFailure != null, label + " reached SafeSaver failure");
        }

        static void CallerCases(AtmosphereMapComponent legacy)
        {
            const string name = "active";
            string path = RecoverySaveContext.FilePathForSavedGame(name);
            int effects = 0;
            Action exit = new RecoveryRequest(rename: false).Guard(() => { Write(name); effects++; });
            exit();
            byte[] prior = File.ReadAllBytes(path);
            Failure("duplicate exit", exit, path, prior);
            Failure("same-tick failed exit", new RecoveryRequest(rename: false).Guard(
                () => { Write(name, Fault.MissingReceipt); effects++; }), path, prior, writerFailed: true);
            Failure("same-tick skipped exit write", new RecoveryRequest(rename: false).Guard(() => { }), path, prior);
            Action stale = new RecoveryRequest(rename: false).Guard(() => { Write(name); effects++; });
            CurrentGameTick++;
            Failure("changed clock", stale, path, prior);
            var swap = new RecoveryRequest(rename: false).Guard(() => { Write(name); effects++; });
            RecoverySaveContext.Game = new object();
            Failure("changed game", swap, path, prior);
            var changed = new RecoveryRequest(rename: false).Guard(() => { Write(name); effects++; });
            RecoverySaveContext.Maps[1] = Owner(27, false, 7).map;
            Failure("replaced map", changed, path, prior);
            RecoverySaveContext.Maps[1] = legacy.map;

            foreach (string newName in new[] { "renamed", "ACTIVE" })
            {
                Action rename = new RecoveryRequest(rename: true).Guard(() =>
                {
                    RecoverySaveContext.permadeathModeUniqueName = newName;
                    Write(newName, newName == "ACTIVE" ? Fault.None : Fault.WrongGas);
                    File.Delete(path);
                    effects++;
                });
                Failure("permadeath rename " + newName, rename, path, prior, writerFailed: newName == "renamed");
                Need(RecoverySaveContext.permadeathModeUniqueName == name, "restored name");
            }
            Need(effects == 1 && reports > 0, "failure reporting without a destructive continuation");

            new RecoveryRequest(rename: true).Guard(() =>
            {
                RecoverySaveContext.permadeathModeUniqueName = "renamed";
                Write("renamed");
                File.Delete(path);
            })();
            Need(!File.Exists(path) && File.Exists(RecoverySaveContext.FilePathForSavedGame("renamed")),
                "rename only deleted the old file after a verified write");
            Console.WriteLine("PASS fresh permadeath write receipt, stale exit rejection, alias protection and name rollback.");
        }

        // Installed RW1.7 rev893 closure identities. Invoke the menu event
        // producers and queue the rename's actual delegate without running it.
        static void CheckVanillaCallerBindings()
        {
            var queue = AccessTools.Field(typeof(LongEventHandler), "eventQueue").GetValue(null);
            var dequeue = AccessTools.Method(queue.GetType(), "Dequeue");
            var menu = AccessTools.Inner(typeof(global::RimWorld.MainMenuDrawer), "<>c");
            var menuTarget = RuntimeHelpers.GetUninitializedObject(menu);
            var rename = AccessTools.Inner(typeof(global::RimWorld.NamePlayerFactionDialogUtility), "<>c__DisplayClass2_0");
            var renameAction = (Action)AccessTools.Method(rename, "<Named>b__0").CreateDelegate(typeof(Action),
                RuntimeHelpers.GetUninitializedObject(rename));

            void Check(Action enqueue)
            {
                enqueue();
                var queued = dequeue.Invoke(queue, null);
                var action = (Action)AccessTools.Field(queued.GetType(), "eventAction").GetValue(queued);
                Need(action.Method.Module == typeof(RecoveryRequest).Module, "actual vanilla caller received the recovery guard");
            }

            try
            {
                Check(() => AccessTools.Method(menu, "<DoMainMenuControls>b__24_6").Invoke(menuTarget, null));
                Check(() => AccessTools.Method(menu, "<DoMainMenuControls>b__24_7").Invoke(menuTarget, null));
                Check(() => LongEventHandler.QueueLongEvent(renameAction, "Autosaving", doAsynchronously: false, null));
                Console.WriteLine("PASS installed RW1.7 menu, OS exit and rename delegate bindings.");
            }
            finally { LongEventHandler.ClearQueuedEvents(); }
        }

        internal static void RunRecoverySaveCases()
        {
            var harmony = new Harmony("ao.transfer.recovery-stock");
            string directory = Directory.CreateTempSubdirectory("ao-recovery-save-").FullName;
            RecoverySaveContext.Directory = directory;
            string path = RecoverySaveContext.FilePathForSavedGame("active");
            try
            {
                harmony.PatchAll(typeof(AtmosphereMapComponent).Assembly);
                RecoverySaveContext.Paused = true;
                RecoverySaveContext.permadeathMode = true;
                RecoverySaveContext.permadeathModeUniqueName = "active";
                var first = Owner(13, active: true, seed: 0x10203040);
                var legacy = Owner(27, active: false, seed: 0xa0b0c0d0);
                RecoverySaveContext.Maps = new List<TestMap> { first.map, legacy.map };
                CurrentGameTick = 600;
                CheckVanillaCallerBindings();

                Failure("wrong grid on absent target", () => Write("active", Fault.WrongGas), path, null, writerFailed: true);
                Write("active");
                byte[] initial = File.ReadAllBytes(path);
                Need(!File.Exists(path + ".old") && first.captures >= 2 && legacy.captures == 0 &&
                    first.settlements > 0 && legacy.settlements == 0, "only recovery owner captured and settled");

                first.map.gasGrid.Words[0]++;
                Write("active");
                byte[] prior = File.ReadAllBytes(path);
                Need(!prior.SequenceEqual(initial) && File.ReadAllBytes(path + ".old").SequenceEqual(initial),
                    "stock overwrite left the previous active save in its backup");
                foreach (Fault fault in new[] { Fault.MissingReceipt, Fault.DuplicateOwner, Fault.WrongMapId,
                    Fault.MissingGas, Fault.WrongGas, Fault.WrongPayload })
                {
                    Failure(fault.ToString(), () => Write("active", fault), path, prior, writerFailed: true);
                    Need(!File.Exists(path + ".old") && !File.Exists(path + ".new"),
                        "SafeSaver cleared its prior backup and rejected output for " + fault);
                }
                Failure("changed grid while writing", () => Write("active", duringWrite: () => first.map.gasGrid.Words[0]++),
                    path, prior, writerFailed: true);
                Failure("changed payload while writing", () => Write("active",
                    duringWrite: () => first.Snapshot = ("moved", "history", "interval")), path, prior, writerFailed: true);
                first.Snapshot = ("delivery", "history", "interval");
                var replacement = Owner(13, true, 0x10203040);
                Failure("replaced owner", () => Write("active", duringWrite: () => RecoverySaveContext.Maps[0] = replacement.map),
                    path, prior, writerFailed: true);
                RecoverySaveContext.Maps[0] = first.map;

                if (OperatingSystem.IsWindows())
                {
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        Failure("blocked stock active rename", () => Write("active"), path, prior, writerFailed: true);
                }

                int priorSettlements = first.settlements;
                first.ordinaryCycleFailure = new InvalidOperationException("Full Normal recovery queue");
                Failure("quarantined owner", () => Write("active"), path, prior);
                Need(first.settlements == priorSettlements && RecoverySaveContext.WriterFailure == null,
                    "saturation refusal before worker settlement and file rotation");
                first.ordinaryCycleFailure = null;
                first.recoveryLoadPending = true;
                Failure("incomplete load preflight", () => Write("active"), path, prior);
                Need(RecoverySaveContext.WriterFailure == null, "rejected before stock writer");
                first.recoveryLoadPending = false;
                CallerCases(legacy);

                RecoverySaveContext.permadeathMode = false;
                Write("normal");
                Write("normal");
                Need(!File.Exists(RecoverySaveContext.FilePathForSavedGame("normal") + ".old"),
                    "stock normal overwrite removed its backup");
                first.recovery = null;
                Write("legacy");
                Need(File.Exists(RecoverySaveContext.FilePathForSavedGame("legacy")), "Legacy save uses stock writer");
                Console.WriteLine("PASS RW1.7 Harmony, SafeSaver, and Scribe checked actual output before rotation.");
            }
            finally
            {
                harmony.UnpatchAll(harmony.Id);
                Scribe.ForceStop();
                RecoverySaveContext.Maps = null;
                Directory.Delete(directory, true);
            }
        }
    }
}
