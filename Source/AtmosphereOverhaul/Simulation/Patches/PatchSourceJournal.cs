using System.Collections.Generic;
using Verse;

namespace AtmosphereOverhaul.Simulation.Patches
{
        public sealed class PatchSourceJournal
    {
        public sealed class Entry : IExposable
        {
            public int Tick;
            public int MapIndex;
            public float Temperature, Moisture, Mist, GroundTemperature;
            public float VelocityX, VelocityZ, Pressure, Oxygen;

            public void ExposeData()
            {
                Scribe_Values.Look(ref Tick, "tick", 0); Scribe_Values.Look(ref MapIndex, "mapIndex", -1);
                Scribe_Values.Look(ref Temperature, "temperature", 0f); Scribe_Values.Look(ref Moisture, "moisture", 0f);
                Scribe_Values.Look(ref Mist, "mist", 0f); Scribe_Values.Look(ref GroundTemperature, "ground", 0f);
                Scribe_Values.Look(ref VelocityX, "velocityX", 0f); Scribe_Values.Look(ref VelocityZ, "velocityZ", 0f);
                Scribe_Values.Look(ref Pressure, "pressure", 0f); Scribe_Values.Look(ref Oxygen, "oxygen", 0f);
            }
        }

        private readonly object sync = new object();
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();

        public void Record(int tick, int mapIndex, float temperature = 0f, float moisture = 0f,
            float mist = 0f, float groundTemperature = 0f, float velocityX = 0f,
            float velocityZ = 0f, float pressure = 0f, float oxygen = 0f)
        {
            long key = ((long)tick << 32) | (uint)mapIndex;
            lock (sync)
            {
                Entry entry;
                if (!entries.TryGetValue(key, out entry))
                {
                    entry = new Entry { Tick = tick, MapIndex = mapIndex };
                    entries[key] = entry;
                }
                entry.Temperature += temperature; entry.Moisture += moisture; entry.Mist += mist;
                entry.GroundTemperature += groundTemperature; entry.VelocityX += velocityX;
                entry.VelocityZ += velocityZ; entry.Pressure += pressure; entry.Oxygen += oxygen;
            }
        }

        public Entry[] CaptureRange(int exclusiveStartTick, int inclusiveEndTick)
        {
            lock (sync)
            {
                List<Entry> result = new List<Entry>();
                foreach (Entry entry in entries.Values)
                    if (entry.Tick > exclusiveStartTick && entry.Tick <= inclusiveEndTick) result.Add(entry);
                result.Sort(delegate(Entry a, Entry b) { return a.Tick.CompareTo(b.Tick); });
                return result.ToArray();
            }
        }

        public void DiscardThrough(int inclusiveTick)
        {
            lock (sync)
            {
                if (entries.Count == 0) return;
                List<long> remove = new List<long>();
                foreach (KeyValuePair<long, Entry> pair in entries)
                    if (pair.Value.Tick <= inclusiveTick) remove.Add(pair.Key);
                for (int i = 0; i < remove.Count; i++) entries.Remove(remove[i]);
            }
        }

        public void ExposeData()
        {
            List<Entry> saved = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                lock (sync) saved = new List<Entry>(entries.Values);
            }
            Scribe_Collections.Look(ref saved, "localAtmospherePatchSourceJournal", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                lock (sync)
                {
                    entries.Clear();
                    if (saved != null)
                        for (int i = 0; i < saved.Count; i++)
                        {
                            Entry entry = saved[i];
                            if (entry == null || entry.MapIndex < 0) continue;
                            long key = ((long)entry.Tick << 32) | (uint)entry.MapIndex;
                            entries[key] = entry;
                        }
                }
            }
        }
    }
}
