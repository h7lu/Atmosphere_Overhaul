#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Xml;

namespace AtmosphereOverhaul.Simulation
{
    // One synchronous SafeSaver call. A component exception can be swallowed
    // inside deep serialization, so require every receipt before finalization.
    internal sealed class BoundedSaveAttempt
    {
        private enum Stage
        {
            Ready, Wrapped, Checking, Writing, Complete, Published, Returned, Failed
        }
        private readonly Dictionary<int, object> pending = new Dictionary<int, object>();
        private readonly (int Id, string Delivery, string History, string Interval)[] snapshots;
        private readonly Dictionary<string, uint[]> grids = new Dictionary<string, uint[]>();
        private readonly string path;
        private readonly int thread = Environment.CurrentManagedThreadId;
        private Stage stage;

        internal BoundedSaveAttempt(string path, params (int Id, object Owner)[] maps)
        {
            Require(!string.IsNullOrEmpty(path) && maps != null && maps.Length > 0);
            this.path = path;
            foreach (var map in maps)
            {
                Require(map.Id >= 0 && map.Owner != null && !pending.ContainsKey(map.Id));
                foreach (var other in pending.Values) Require(!ReferenceEquals(map.Owner, other));
                pending.Add(map.Id, map.Owner);
            }
        }

        // Freeze owner and payload expectations together before the save call.
        internal BoundedSaveAttempt(string path,
            params (int Id, object Owner, string Delivery, string History, string Interval)[] maps)
            : this(path, Array.ConvertAll(maps, map => (map.Id, map.Owner)))
        {
            snapshots = Array.ConvertAll(maps, map => (map.Id, map.Delivery, map.History, map.Interval));
        }

        // Freeze vanilla's receiver bytes with the AO payload, before the save call.
        // These are verification data only. The save already has a gas grid.
        internal void BindGrid(int id, object owner, uint[] words)
        {
            string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Require(stage == Stage.Ready && snapshots != null && pending.TryGetValue(id, out var expected)
                && ReferenceEquals(owner, expected) && words != null && words.Length > 0 && !grids.ContainsKey(key));
            grids.Add(key, (uint[])words.Clone());
        }

        private void Require(bool valid)
        {
            if (valid && Environment.CurrentManagedThreadId == thread) return;
            stage = Stage.Failed;
            throw new InvalidOperationException("Invalid or incomplete bounded save attempt.");
        }

        internal Action Wrap(string target, Action save, Action check)
        {
            Require(stage == Stage.Ready && target == path && save != null && check != null);
            stage = Stage.Wrapped;
            return () =>
            {
                Require(stage == Stage.Wrapped);
                try
                {
                    stage = Stage.Checking;
                    check();
                    Require(stage == Stage.Checking);
                    stage = Stage.Writing;
                    save();
                    Require(stage == Stage.Writing && pending.Count == 0);
                    stage = Stage.Checking;
                    check();
                    Require(stage == Stage.Checking);
                    stage = Stage.Complete;
                }
                catch
                {
                    stage = Stage.Failed;
                    throw;
                }
            };
        }

        internal void Complete(int id, object owner)
        {
            Require(stage == Stage.Writing && pending.TryGetValue(id, out var expected)
                && ReferenceEquals(owner, expected));
            pending.Remove(id);
        }

        internal void Published(string target)
        {
            Require(stage == Stage.Complete && target == path);
            stage = Stage.Published;
        }

        // SafeSaver can fail before entering its delegate. A retained
        // callback must be inert as soon as the outer save call returns.
        internal void EndCall()
        {
            stage = stage == Stage.Published && Environment.CurrentManagedThreadId == thread
                ? Stage.Returned : Stage.Failed;
        }

        // The stock writer has closed its output and can still discard it.
        internal void VerifyOutput(string file)
        {
            Require(stage == Stage.Complete && snapshots != null);
            using (var input = File.OpenRead(file)) VerifyStaged(input, grids, snapshots);
        }

        // Deep serialization can succeed yet put a value on the wrong map.
        // Check the actual RW1.7 envelope in one pass before publishing the stage.
        internal static void VerifyStaged(Stream input,
            params (int Id, string Delivery, string History, string Interval)[] maps) =>
            VerifyStaged(input, new Dictionary<string, uint[]>(), maps);

        internal static void VerifyStaged(Stream input, Dictionary<string, uint[]> grids,
            params (int Id, string Delivery, string History, string Interval)[] maps)
        {
            const string owner = "AtmosphereOverhaul.RimWorld.AtmosphereMapComponent";
            void Check(bool ok)
            {
                if (!ok) throw new InvalidOperationException("Invalid atmosphere save map or payload.");
            }
            var remaining = new Dictionary<string, (string Delivery, string History, string Interval)>();
            Check(maps != null && maps.Length > 0);
            foreach (var map in maps)
            {
                string key = map.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                // A participating map without a checkpoint still owes an owner receipt.
                bool absent = map.Delivery == null && map.History == null && map.Interval == null;
                Check(map.Id >= 0 && !remaining.ContainsKey(key) && (absent ||
                    !string.IsNullOrEmpty(map.Delivery) && !string.IsNullOrEmpty(map.History) && map.Interval != ""));
                remaining.Add(key, (map.Delivery, map.History, map.Interval));
            }

            bool game = false, list = false, components = false, component = false;
            bool grid = false, sawGrid = false, sawDensity = false;
            bool sawGame = false, sawList = false, sawComponents = false, sawOwner = false;
            string id = null, delivery = null, history = null, interval = null;
            using (var xml = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            {
                string Value()
                {
                    Check(!xml.HasAttributes && !xml.IsEmptyElement);
                    string text = xml.ReadString();
                    Check(xml.NodeType == XmlNodeType.EndElement && text.Length > 0);
                    return text;
                }
                while (xml.Read())
                {
                    int depth = xml.Depth;
                    if (xml.NodeType == XmlNodeType.EndElement && depth == 3 && list)
                    {
                        Check(id != null && sawOwner && remaining.TryGetValue(id, out var expected)
                            && delivery == expected.Delivery && history == expected.History && interval == expected.Interval);
                        Check(!grids.ContainsKey(id) || sawDensity);
                        remaining.Remove(id);
                    }
                    if (xml.NodeType != XmlNodeType.Element) continue;
                    string name = xml.Name;
                    if (depth == 0) Check(name == "savegame" && !xml.HasAttributes);
                    if (depth == 1)
                    {
                        game = name == "game";
                        if (game) { Check(!sawGame && !xml.HasAttributes); sawGame = true; }
                    }
                    if (depth == 2)
                    {
                        list = game && name == "maps";
                        if (list) { Check(!sawList && !xml.HasAttributes); sawList = true; }
                    }
                    if (depth == 3 && list)
                    {
                        Check(name == "li" && !xml.IsEmptyElement && !xml.HasAttributes);
                        id = delivery = history = interval = null;
                        sawComponents = sawOwner = sawGrid = sawDensity = grid = false;
                    }
                    if (depth == 4)
                    {
                        grid = list && name == "gasGrid" && grids.Count != 0;
                        if (grid)
                        {
                            Check(!sawGrid && !sawComponents && id != null && !xml.HasAttributes);
                            sawGrid = true;
                        }
                        components = list && name == "components";
                        if (components) { Check(!sawComponents && !xml.HasAttributes); sawComponents = true; }
                        if (list && name == "uniqueID") { Check(id == null); id = Value(); }
                    }
                    if (depth == 5)
                    {
                        if (grid && (name == "gasDensity" || name == "gasDensityDeflate") &&
                            grids.TryGetValue(id, out var words))
                        {
                            Check(!sawDensity);
                            sawDensity = true;
                            var data = Convert.FromBase64String(Value());
                            using (var bytes = new MemoryStream(data))
                            using (Stream source = name == "gasDensity" ? (Stream)bytes :
                                new DeflateStream(bytes, CompressionMode.Decompress))
                            using (var reader = new BinaryReader(source))
                            {
                                foreach (uint word in words) Check(reader.ReadUInt32() == word);
                                Check(source.ReadByte() == -1);
                            }
                        }
                        component = components && name == "li" && xml.GetAttribute("Class") == owner;
                        if (component) { Check(!sawOwner && xml.AttributeCount == 1); sawOwner = true; }
                    }
                    if (name == "aoDuctDelivery" || name == "aoDuctHistory" || name == "aoDuctInterval")
                    {
                        Check(depth == 6 && component);
                        if (name == "aoDuctDelivery") { Check(delivery == null); delivery = Value(); }
                        else if (name == "aoDuctHistory") { Check(history == null); history = Value(); }
                        else { Check(interval == null); interval = Value(); }
                    }
                }
            }
            Check(remaining.Count == 0);
        }
    }
}
#endif
