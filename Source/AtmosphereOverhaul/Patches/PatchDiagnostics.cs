using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace AtmosphereOverhaul.Patches
{
    [StaticConstructorOnStartup]
    internal static class PatchDiagnostics
    {
        private const string OurIdPrefix = "h7lu.AtmosphereOverhaul";

        static PatchDiagnostics()
        {
            try { Report(); }
            catch (Exception ex) { Log.Warning("[AtmosphereOverhaul] Co-patch report failed: " + ex.Message); }
        }

        private static bool Ours(string owner) { return owner != null && owner.StartsWith(OurIdPrefix, StringComparison.Ordinal); }

        private static bool CanSkip(Patch p) { return p.PatchMethod != null && p.PatchMethod.ReturnType == typeof(bool); }

        private static string Describe(string kind, Patch p)
        {
            return kind + " " + p.owner + ":" + (p.PatchMethod.DeclaringType != null ? p.PatchMethod.DeclaringType.Name : "?") + "." + p.PatchMethod.Name
                + (kind == "prefix" && CanSkip(p) ? " [can skip]" : "") + " prio " + p.priority;
        }

        private static void Report()
        {
            var lines = new List<string>();
            int hazards = 0;
            foreach (MethodBase method in Harmony.GetAllPatchedMethods().ToList())
            {
                HarmonyLib.Patches info = Harmony.GetPatchInfo(method);
                if (info == null) continue;
                if (!info.Owners.Any(Ours) || !info.Owners.Any(o => !Ours(o))) continue;
                var parts = new List<string>();
                foreach (Patch p in info.Prefixes) parts.Add(Describe("prefix", p));
                foreach (Patch p in info.Postfixes) parts.Add(Describe("postfix", p));
                foreach (Patch p in info.Transpilers) parts.Add(Describe("transpiler", p));
                foreach (Patch p in info.Finalizers) parts.Add(Describe("finalizer", p));
                string note = "";
                bool oursSkips = info.Prefixes.Any(p => Ours(p.owner) && CanSkip(p));
                if (oursSkips && info.Prefixes.Any(p => !Ours(p.owner) && CanSkip(p))) { note += "  <-- both skip"; hazards++; }
                else if (oursSkips && info.Transpilers.Any(t => !Ours(t.owner))) { note += "  <-- our skip bypasses their transpiler"; hazards++; }
                lines.Add("  " + (method.DeclaringType != null ? method.DeclaringType.FullName : "?") + "." + method.Name + ": " + string.Join("; ", parts.ToArray()) + note);
            }
            if (lines.Count == 0)
            {
                Log.Message("[AtmosphereOverhaul] Co-patch report: no other mod patches a method we patch.");
                return;
            }
            lines.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.AppendLine("[AtmosphereOverhaul] Co-patch report: " + lines.Count + " method(s) we patch are also patched by another mod (" + hazards + " with a possible conflict).");
            foreach (string l in lines) sb.AppendLine(l);
            Log.Message(sb.ToString().TrimEnd());
        }
    }
}
