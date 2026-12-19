// Drives the built RW1.7 DBH compatibility assembly against the real game types.
// Usage: dotnet run --project Tests/DbhHeatReload -c Release -- <folder>...
// The folders hold the game, the DBH 1.7 assemblies, AtmosphereOverhaul.dll and
// AtmosphereOverhaul.DBH.dll. Nothing is copied and the game is not started.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

static class Cases
{
    const string Prefix = "AO.DBH.TempControl.";
    static object game, ticks, def, map, air;
    static Type heat, building;
    static MethodInfo controllerFor, unload;
    static IDictionary table;

    static void Check(bool ok, string reason) { if (!ok) throw new Exception("FAIL " + reason); }
    static object Bare(Type t) => RuntimeHelpers.GetUninitializedObject(t);
    static void Set(object o, string field, object value) => AccessTools.Field(o.GetType(), field).SetValue(o, value);

    // One save's radiator. Every load creates a new object with the same id and def.
    static object Device(int id)
    {
        object d = Bare(building);
        Set(d, "thingIDNumber", id);
        Set(d, "def", def);
        return d;
    }

    static int Interval(object device, int tick)
    {
        Set(ticks, "ticksGameInt", tick);
        object c = controllerFor.Invoke(null, new[] { device });
        return (int)AccessTools.Field(c.GetType(), "interval").GetValue(c);
    }

    static int Main(string[] folders)
    {
        Check(folders.Length > 0, "usage: pass the assembly folders");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string file = folders.Select(f => Path.Combine(f, new AssemblyName(e.Name).Name + ".dll")).FirstOrDefault(File.Exists);
            return file == null ? null : Assembly.LoadFrom(Path.GetFullPath(file));
        };
        var compat = Assembly.Load("AtmosphereOverhaul.DBH");
        var verse = Assembly.Load("Assembly-CSharp");
        heat = compat.GetType("AtmosphereOverhaul.DBH.DbhHeat", true);
        building = verse.GetType("Verse.Building", true);
        controllerFor = AccessTools.Method(heat, "ControllerFor");
        table = (IDictionary)AccessTools.Field(heat, "controllers").GetValue(null);
        def = Bare(verse.GetType("Verse.ThingDef", true));
        ticks = Bare(verse.GetType("Verse.TickManager", true));
        game = Bare(verse.GetType("Verse.Game", true));
        Set(game, "tickManager", ticks);
        CreateMap(verse, Assembly.Load("AtmosphereOverhaul"));
        AccessTools.Field(verse.GetType("Verse.Current", true), "gameInt").SetValue(null, game);

        Ordinary();
        EarlierTick();
        RestoredSlots();
        Unload(compat, verse);
        Console.WriteLine("DbhHeatReload PASS");
        return 0;
    }

    static void Ordinary()
    {
        object d = Device(1);
        Check(Interval(d, 5000) == 250, "first run uses the default");
        Check(Interval(d, 5250) == 250, "regular run");
        Check(Interval(d, 5750) == 500, "late run keeps its elapsed ticks");
        Check(Interval(d, 99750) == 2500, "long gap stays capped at one hour");
    }

    // The controller outlived its game. Its last tick is in the future or is now.
    static void EarlierTick()
    {
        Interval(Device(2), 9000);
        object reloaded = Device(2);
        Check(table.Contains(reloaded), "a reloaded device equals its unloaded self");
        Check(Interval(reloaded, 5000) == 250, "negative elapsed time uses the default");
        Check(Interval(reloaded, 5250) == 250, "next run after the fallback");
        Check(Interval(Device(2), 5250) == 250, "zero elapsed time uses the default");
    }

    // One 4x4 map with the source table a load leaves behind. No simulation runs.
    static void CreateMap(Assembly verse, Assembly mod)
    {
        map = Bare(verse.GetType("Verse.Map", true));
        Set(map, "uniqueID", 7);
        var info = Bare(AccessTools.Field(map.GetType(), "info").FieldType);
        Set(info, "sizeInt", Activator.CreateInstance(verse.GetType("Verse.IntVec3", true), 4, 1, 4));
        Set(map, "info", info);
        Set(map, "cellIndices", Activator.CreateInstance(verse.GetType("Verse.CellIndices", true), 4, 4));
        air = Bare(mod.GetType("AtmosphereOverhaul.RimWorld.AtmosphereMapComponent", true));
        Set(air, "map", map);
        Set(air, "continuousSourcesLock", new object());
        Set(air, "continuousSources", Activator.CreateInstance(AccessTools.Field(air.GetType(), "continuousSources").FieldType));
        Set(air, "nextContinuousSourceId", 1);
        Set(air, "temporalPatchManager", Activator.CreateInstance(AccessTools.Field(air.GetType(), "temporalPatchManager").FieldType, 4, 4));
        var engine = Bare(AccessTools.Field(air.GetType(), "engine").FieldType);
        foreach (var size in new[] { ("Width", 4), ("Height", 4), ("Size", 16) })
            AccessTools.Property(engine.GetType(), size.Item1).SetValue(engine, size.Item2);
        Set(air, "engine", engine);
        var components = (IList)Activator.CreateInstance(AccessTools.Field(map.GetType(), "components").FieldType);
        components.Add(air);
        Set(map, "components", components);
        var maps = (IList)Activator.CreateInstance(AccessTools.Field(game.GetType(), "maps").FieldType);
        maps.Add(map);
        Set(game, "maps", maps);
    }

    static object Rates(float temperature)
    {
        object rates = Activator.CreateInstance(heat.Assembly.GetReferencedAssemblies().Where(a => a.Name == "AtmosphereOverhaul")
            .Select(a => Assembly.Load(a)).Single().GetType("AtmosphereOverhaul.RimWorld.AtmosphereSourceRates", true));
        Set(rates, "TemperaturePerTick", temperature);
        return rates;
    }

    static void Restore(object owner, string key, int cell, float rate) =>
        Check((int)AccessTools.Method(air.GetType(), "RegisterContinuousSource").Invoke(air, new[] { owner, key, cell, Rates(rate) }) > 0, "source " + key);

    static float Rate(object owner, string key)
    {
        foreach (object s in ((IDictionary)AccessTools.Field(air.GetType(), "continuousSources").GetValue(air)).Values)
            if (AccessTools.Field(s.GetType(), "Owner").GetValue(s) == owner && (string)AccessTools.Field(s.GetType(), "SourceKey").GetValue(s) == key)
            {
                object rates = AccessTools.Field(s.GetType(), "RatesPerTick").GetValue(s);
                return (float)AccessTools.Field(rates.GetType(), "TemperaturePerTick").GetValue(rates);
            }
        throw new Exception("FAIL missing source " + key);
    }

    // A cooler saved with two outlets runs with one after the load.
    static void RestoredSlots()
    {
        Set(ticks, "ticksGameInt", 5000);
        object cooler = Device(4), other = Device(5);
        Restore(cooler, Prefix + 0, 5, -0.5f);
        Restore(cooler, Prefix + 1, 6, -0.5f);
        Restore(cooler, "Another.Mod.0", 7, 0.25f);
        Restore(other, Prefix + 1, 9, -0.75f);

        object c = controllerFor.Invoke(null, new[] { cooler });
        object slots = AccessTools.Field(c.GetType(), "slots").GetValue(c);
        MethodInfo set = AccessTools.Method(slots.GetType(), "Set"), zero = AccessTools.Method(slots.GetType(), "ZeroFrom");
        Type cell = set.GetParameters()[2].ParameterType;
        set.Invoke(slots, new[] { cooler, 0, Activator.CreateInstance(cell, 1, 0, 1), Rates(-1f) });
        zero.Invoke(slots, new[] { cooler, (object)1 });
        Check(Rate(cooler, Prefix + 0) == -1f, "the outlet in use takes the new rate");
        Check(Rate(cooler, Prefix + 1) == 0f, "the unused restored outlet stops");
        Check(Rate(cooler, "Another.Mod.0") == 0.25f, "sources outside the controller stay");
        Check(Rate(other, Prefix + 1) == -0.75f, "other devices stay");

        // Only the first run after a load clears. Later runs keep both outlets.
        set.Invoke(slots, new[] { cooler, 1, Activator.CreateInstance(cell, 2, 0, 1), Rates(-1f) });
        controllerFor.Invoke(null, new[] { cooler });
        Check(Rate(cooler, Prefix + 0) == -1f && Rate(cooler, Prefix + 1) == -1f, "later runs do not clear");
    }

    // The real game method with the real patch, on a game that holds no maps or world.
    static void Unload(Assembly compat, Assembly verse)
    {
        unload = AccessTools.Method(verse.GetType("Verse.Profile.MemoryUtility", true), "ClearAllMapsAndWorld");
        var patches = compat.GetTypes().Where(t => t.GetCustomAttributes<HarmonyPatch>()
            .Any(a => a.info.declaringType == unload.DeclaringType && a.info.methodName == unload.Name)).ToArray();
        Check(patches.Length == 1, "one unload patch");
        AccessTools.Field(verse.GetType("Verse.Prefs", true), "data").SetValue(null, Bare(verse.GetType("Verse.PrefsData", true)));
        new Harmony("AO.Tests.DbhHeatReload").CreateClassProcessor(patches[0]).Patch();
        Interval(Device(3), 9000);
        Check(table.Count > 0, "controllers before unload");
        unload.Invoke(null, null);
        Check(table.Count == 0, "unload clears the controllers");
        CreateMap(verse, Assembly.Load("AtmosphereOverhaul"));
        // A later save would otherwise reach the one-hour cap.
        Check(Interval(Device(3), 99000) == 250, "first run in a later save uses the default");
    }
}
