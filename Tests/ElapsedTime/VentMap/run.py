"""Compile actual vent recovery and map projection methods against small map stubs."""
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
AO = HERE.parents[2] / "1.6/Source/AtmosphereOverhaul"


def symbol(source, marker):
    start = source.index(marker)
    brace = source.index("{", start)
    depth = 0
    for i in range(brace, len(source)):
        if source[i] == "{": depth += 1
        elif source[i] == "}":
            depth -= 1
            if not depth: return source[start:i + 1]
    raise ValueError(f"Unbalanced symbol: {marker}")


def main():
    component = (AO / "RimWorld/AtmosphereMapComponent.VentCommands.cs").read_text(encoding="utf-8-sig")
    refresh = (AO / "RimWorld/AtmosphereMapComponent.RecoveryVent.cs").read_text(encoding="utf-8-sig")
    recovery = (AO / "RimWorld/AtmosphereMapComponent.NormalRecovery.cs").read_text(encoding="utf-8-sig")
    history = (AO / "Simulation/RecoveryVentHistory.cs").read_text(encoding="utf-8-sig")
    vent = (AO / "Buildings/AirVent.cs").read_text(encoding="utf-8-sig")
    builder = (AO / "RimWorld/MapObstacleMaskBuilder.cs").read_text(encoding="utf-8-sig")
    comp_methods = [symbol(component, "internal bool RecordRecoveryVent("),
              symbol(component, "private RecoveryVentHistory StageLiveOpeningHistory("),
              symbol(refresh, "private void RefreshRecoveryMap("),
              symbol(component, "private float ServedLimit("),
              symbol(component, "private LocalAtmosphereEngine.WallLeakPairs WallAtCut(").replace("private ", "internal ", 1),
              symbol(component, "private Dictionary<int, float> ServedOpeningLimits(").replace("private ", "internal "),
              symbol(component, "private bool OrdinaryDoor("),
              symbol(component, "internal bool RecordRecoveryDoor("),
              symbol(component, "private void ValidateLiveOpenings("),
              symbol(component, "private string WithVentHistory("),
              symbol(component, "private void PrepareSavedVents("),
              symbol(component, "private void RestoreSavedVents(")]
    vent_methods = [symbol(vent, "private void MarkDirty("), symbol(vent, "public void ApplySpeedLimit(")]
    map_methods = [
              symbol(builder, "private static bool Passable("),
              symbol(builder, "private void BuildVents("),
              symbol(builder, "private static bool IsWallMount("),
              symbol(builder, "internal static IEnumerable<Building> AllVentCandidates("),
              symbol(builder, "internal static float[] PreviewRecoveryMask(")]
    comp_methods = [m.replace("private string WithVentHistory(", "internal string WithVentHistory(")
                    .replace("private void PrepareSavedVents(", "internal void PrepareSavedVents(")
                    .replace("private void RestoreSavedVents(", "internal void RestoreSavedVents(") for m in comp_methods]
    with TemporaryDirectory() as temp:
        d = Path(temp)
        (d / "VentMap.csproj").write_text("""<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>latest</LangVersion></PropertyGroup></Project>""")
        template = (HERE / "Cases.cs").read_text(encoding="utf-8-sig")
        template = template.replace("// COMPONENT_METHODS", "\n".join(comp_methods))
        template = template.replace("// REBIND", symbol(recovery, "internal void RebindWalls("))
        template = template.replace("// VENT_METHODS", "\n".join(vent_methods))
        template = template.replace("// MAP_METHODS", "\n".join(map_methods))
        (d / "History.cs").write_text("#define AO_B10_RECOVERY\n" + history)
        (d / "WallLeakBuilder.cs").write_bytes((AO / "RimWorld/WallLeakBuilder.cs").read_bytes())
        (d / "Linked.cs").write_text("#define AO_B10_RECOVERY\n" + template)
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(d)], check=True, cwd=d)


if __name__ == "__main__": main()
