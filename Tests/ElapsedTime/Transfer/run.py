"""Run detached transfer tests, optionally with RW1.7 Scribe and SafeSaver."""
from pathlib import Path
import argparse
import hashlib
import xml.etree.ElementTree as ET
import subprocess
from xml.sax.saxutils import escape
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
AO = HERE.parents[2] / "1.6/Source/AtmosphereOverhaul"


def extract(source, start, end):
    if source.count(start) != 1 or source.count(end) != 1:
        raise ValueError("Legacy transfer sites changed")
    return source[source.index(start):source.index(end, source.index(start))]


def extract_class(source, start):
    begin = source.index(start)
    declaration = source.index("private static class", begin) if start.startswith("[") else begin
    brace = source.index("{", declaration)
    depth = 0
    for index in range(brace, len(source)):
        if source[index] == "{":
            depth += 1
        elif source[index] == "}":
            depth -= 1
            if depth == 0:
                return source[begin:index + 1]
    raise ValueError("RecoverySave class is not balanced")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--scribe", type=Path, metavar="RW17_DIRECTORY")
    parser.add_argument("--legacy-b", type=Path, metavar="B_V4_SAVE")
    parser.add_argument("--harmony", type=Path, metavar="HARMONY_DLL",
                        help="Defaults to the Steam Harmony mod beside the RW1.7 installation")
    args = parser.parse_args()
    game = args.scribe
    if (args.legacy_b or args.harmony) and not game:
        parser.error("--legacy-b and --harmony need --scribe")
    legacy = (AO / "RimWorld/AtmosphereMapComponent.Ducts.cs").read_text(encoding="utf-8-sig")
    methods = extract(legacy, "private void TransferDuctState(", "private void ExposeDucts(")
    fields = extract(legacy, "public sealed class DuctCellSave : IExposable", "public void ExposeData()")
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        reference = ""
        if game:
            dll = (game / "Assembly-CSharp.dll").resolve(strict=True)
            harmony = (args.harmony or dll.parents[2] /
                       "workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll").resolve(strict=True)
            reference = f"""<PropertyGroup><DefineConstants>RW17_SCRIBE</DefineConstants></PropertyGroup>
  <ItemGroup><Reference Include="Assembly-CSharp"><HintPath>{escape(str(dll))}</HintPath></Reference>
    <Reference Include="UnityStubs"><HintPath>{escape(str(dll.with_name('UnityStubs.dll')))}</HintPath></Reference>
    <Reference Include="0Harmony"><HintPath>{escape(str(harmony))}</HintPath></Reference>
  </ItemGroup>"""
            if args.legacy_b:
                with args.legacy_b.open("rb") as stream:
                    digest = hashlib.file_digest(stream, "sha256").hexdigest()
                if digest != "989309e065a88de36d89a9541a23462a1734e7a93ec55bccb15a4da510a037dd":
                    raise ValueError("Unexpected B v4 replay input")
                node, = ET.parse(args.legacy_b).findall(
                    ".//*[@Class='AtmosphereOverhaul.RimWorld.AtmosphereMapComponent']")
                if node.find("ductCells") is None:
                    raise ValueError("Expected a populated Legacy duct map")
                ET.ElementTree(node).write(folder / "legacy.xml", encoding="utf-8")
            (folder / "AtmosphereScribeUtility.cs").write_bytes(
                (AO / "RimWorld/AtmosphereScribeUtility.cs").read_bytes())
            gas = (AO / "Gases/AtmosphereGasManager.cs").read_text(encoding="utf-8-sig")
            ducts = (AO / "Gases/AtmosphereGasManager.Ducts.cs").read_text(encoding="utf-8-sig")
            bodies = [
                extract(ducts, "internal bool HasPendingDuctGas", "internal void ApplyPendingDuctGasIfIdle()"),
                ducts[ducts.index("private void ApplyPendingDuctGas("):ducts.rindex("    }")],
                extract(gas, "private float ReadGasDensity(", "private float SamplePatchGas("),
                extract(gas, "private void SetPackedDirect(", "private void DirtyGasCell("),
                extract(gas, "private static byte ClampGasDensity(", "private static byte ApplyGasDelta("),
                extract(gas, "private static byte GetPackedDensity(", "private sealed class GasBatchContext"),
                extract(gas, "public void ExposeData()", "public bool TryGetDensity(AtmosphereGasDef"),
            ]
            (folder / "Gas.cs").write_text(
                "#define RW17\nusing System; using System.Collections.Generic; using System.Globalization; using System.Linq; "
                "using Verse; using AtmosphereOverhaul.Simulation; "
                "partial class BoundaryTransfer { sealed partial class Receiver {\n"
                + "\n".join(bodies) + "}}", encoding="utf-8")
            for name in ("DeliveryScribe.cs", "StockOrderCases.cs"):
                (folder / name).write_bytes((HERE / name).read_bytes())
            receiver = (HERE / "Receiver.cs").read_text(encoding="utf-8-sig")
            if receiver.count("sealed class AtmosphereMapComponent") != 1:
                raise ValueError("Receiver owner fixture changed")
            (folder / "Receiver.cs").write_text(
                receiver.replace("sealed class AtmosphereMapComponent", "sealed partial class AtmosphereMapComponent", 1),
                encoding="utf-8")
            exit_cases = (HERE / "ExitCases.cs").read_text(encoding="utf-8-sig")
            marker = "static void ExitCases()\n    {"
            if exit_cases.count(marker) != 1:
                raise ValueError("ExitCases entry point changed")
            exit_cases = exit_cases.replace(marker, marker + "\n        AtmosphereOverhaul.RimWorld.AtmosphereMapComponent.RunRecoverySaveCases();", 1)
            (folder / "ExitCases.cs").write_text(exit_cases, encoding="utf-8")
            (folder / "RecoverySaveCases.cs").write_bytes((HERE / "RecoverySaveCases.cs").read_bytes())
            recovery_source = (AO / "RimWorld/AtmosphereMapComponent.RecoverySave.cs").read_text(encoding="utf-8-sig")
            callers = (AO / "RimWorld/AtmosphereMapComponent.RecoveryCallers.cs").read_text(encoding="utf-8-sig")
            recovery_class = "\n".join([
                "[ThreadStatic] private static RecoverySave stockSave;",
                extract_class((AO / "RimWorld/AtmosphereMapComponent.cs").read_text(encoding="utf-8-sig"),
                              "private void RequireOrdinarySaveEntry()"),
                extract_class(recovery_source, "private sealed class RecoverySave"),
                extract_class(recovery_source, "[HarmonyPatch(typeof(GameDataSaveLoader)"),
                extract_class(recovery_source, "[HarmonyPatch(typeof(SafeSaver)"),
                extract_class(recovery_source, "[HarmonyPatch(typeof(ScribeSaver)"),
                extract_class(callers, "private static bool HasRecoveryOwner()"),
                extract_class(callers, "private sealed class RecoveryRequest"),
                extract_class(callers, "[HarmonyPatch]"),
            ])
            recovery_class = recovery_class.replace("Current.Game", "RecoverySaveContext.Game")
            recovery_class = recovery_class.replace("readonly Game game", "readonly object game")
            recovery_class = recovery_class.replace("Find.GameInfo.", "RecoverySaveContext.")
            recovery_class = recovery_class.replace("Find.TickManager.Paused", "RecoverySaveContext.Paused")
            recovery_class = recovery_class.replace("Find.Maps", "RecoverySaveContext.Maps")
            recovery_class = recovery_class.replace("GenFilePaths.FilePathForSavedGame", "RecoverySaveContext.FilePathForSavedGame")
            (folder / "RecoverySaveLinked.cs").write_text(
                "using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Reflection;\n"
                "using AtmosphereOverhaul.Simulation; using HarmonyLib; using RimWorld; using Verse;\n"
                "namespace AtmosphereOverhaul.RimWorld { public sealed partial class AtmosphereMapComponent {\n"
                + recovery_class + "\n}}\n", encoding="utf-8")
            save_attempt = (AO / "Simulation/BoundedSaveAttempt.cs").read_text(encoding="utf-8-sig")
            (folder / "BoundedSaveAttempt.cs").write_text(
                "#define RW17\n#define RW17\n" + save_attempt, encoding="utf-8")
        (folder / "Transfer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>7.3</LangVersion>
  </PropertyGroup>
  {reference}
</Project>""", encoding="utf-8")
        deliveries = (AO / "Simulation/DuctDeliveries.cs").read_text(encoding="utf-8-sig")
        (folder / "DuctDeliveries.cs").write_text(
            "#define RW17\n" + deliveries, encoding="utf-8")
        (folder / "DuctNetwork.cs").write_text(
            "#define RW17\n" +
            (AO / "Simulation/DuctNetwork.cs").read_text(encoding="utf-8-sig"), encoding="utf-8")
        # Keep RW17 local to the linked sources, so it cannot alter
        # the legacy transfer extraction or the detached fixture stubs.
        for name in ("DuctNetwork.BoundedMigration.cs", "DuctNetwork.BoundedCheckpoint.cs", "BoundedDuctCycle.cs"):
            source = (AO / "Simulation" / name).read_text(encoding="utf-8-sig")
            (folder / name).write_text("#define RW17\n" + source, encoding="utf-8")
        fence = (AO / "Simulation/AffineCycleFence.cs").read_text(encoding="utf-8-sig")
        worker_status = extract(fence, "internal static void RequireSettledSuccess(", "// Completion is not consumption.")
        (folder / "WorkerStatus.cs").write_text(
            "using System; using System.Threading.Tasks;\n"
            "namespace AtmosphereOverhaul.Simulation { static class AffineCycleFence {\n"
            + worker_status + "}}\n", encoding="utf-8")
        component = (AO / "RimWorld/AtmosphereMapComponent.cs").read_text(encoding="utf-8-sig")
        guards = extract(component, "private void RequireOrdinaryWorkersHealthy(",
                         "private void RequireOrdinarySaveBoundary(")
        if game:
            guards += extract_class(component, "private void SettleOrdinaryWorkersForSave()")
            checkpoint = (AO / "RimWorld/AtmosphereMapComponent.RecoverySave.cs").read_text(encoding="utf-8-sig")
            guards += extract(checkpoint, "private void SettleBoundedSaveWorkers(",
                              "private (string Delivery, string History, string Interval) CaptureRecoverySnapshot(")
        (folder / "OrdinaryQueueGuards.cs").write_text(
            "using System; using AtmosphereOverhaul.Simulation;\n"
            "partial class BoundaryTransfer { sealed partial class OrdinaryQueueOwner {\n"
            + guards + "}}\n", encoding="utf-8")
        (folder / "Legacy.cs").write_text(
            "using System; using System.Collections.Generic; using AtmosphereOverhaul.Simulation;\n" +
            "partial class BoundaryTransfer {\n" +
            fields.replace(" : IExposable", "") + "}\n" + methods + "}\n", encoding="utf-8")
        (folder / "Cases.cs").write_bytes((HERE / "Cases.cs").read_bytes())
        (folder / "SplitCases.cs").write_bytes((HERE / "SplitCases.cs").read_bytes())
        (folder / "Migration.cs").write_bytes((HERE / "Migration.cs").read_bytes())
        (folder / "QueueCases.cs").write_bytes((HERE / "QueueCases.cs").read_bytes())
        (folder / "CheckpointCases.cs").write_bytes((HERE / "CheckpointCases.cs").read_bytes())
        (folder / "SaveCases.cs").write_bytes((HERE / "SaveCases.cs").read_bytes())
        opened = (AO / "Simulation/LocalAtmosphereEngine.Dissipation.cs").read_text(encoding="utf-8-sig")
        engine = (AO / "Simulation/LocalAtmosphereEngine.cs").read_text(encoding="utf-8-sig")
        blocked = extract(engine, "public void SetBlockedCellsToAmbient(", "public float GetTemperature(")
        (folder / "Mask.cs").write_text(
            "using System; partial class Mask {\n" + opened[opened.index("internal void ReconcileOpenedCells("):
            opened.rindex("    }")] + blocked + "}\n", encoding="utf-8")
        (folder / "VentHistoryCases.cs").write_bytes((HERE / "VentHistoryCases.cs").read_bytes())
        (folder / "RecoveryVentHistory.cs").write_text(
            "#define RW17\n" +
            (AO / "Simulation/RecoveryVentHistory.cs").read_text(encoding="utf-8-sig"), encoding="utf-8")
        vents = (AO / "Simulation/LocalAtmosphereEngine.Vents.cs").read_text(encoding="utf-8-sig")
        (folder / "Vents.cs").write_text(
            "using System; partial class Mask {\n" +
            extract(vents, "public sealed class VentCells", "private void ClampVentVelocities()") +
            "}\n", encoding="utf-8")
        (folder / "MaskCases.cs").write_bytes((HERE / "MaskCases.cs").read_bytes())
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(folder)], check=True, cwd=folder)


if __name__ == "__main__":
    main()
