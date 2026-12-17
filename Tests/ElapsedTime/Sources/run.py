"""Compile selected source accounting paths in a detached fixture."""
import argparse
import base64
import os
from pathlib import Path
import xml.etree.ElementTree as ET
import zlib
import subprocess
from tempfile import TemporaryDirectory
from xml.sax.saxutils import escape

HERE = Path(__file__).resolve().parent
AO = HERE.parents[2] / "1.6/Source/AtmosphereOverhaul"


def block(text, signature):
    if text.count(signature) != 1:
        raise ValueError("Source site changed: " + signature)
    start = text.index(signature)
    depth = 0
    for i in range(text.index("{", start), len(text)):
        depth += (text[i] == "{") - (text[i] == "}")
        if not depth:
            return text[start:i + 1]
    raise ValueError(signature)


def drop_vents(text):
    start = text.index("#if RW17\n                        if (PendingVents)")
    return text[:start] + text[text.index("#endif", start) + len("#endif"):]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pending-v5", type=Path, help="Replay the isolated R2 queue and exact paused air fields")
    parser.add_argument("--paused-branch", type=Path, help="Replay a pinned v5 AOS5 checkpoint .rws")
    parser.add_argument("--scribe", type=Path, metavar="RW17_DIRECTORY",
                        help="Exercise pending sections through the installed RW1.7 Scribe")
    args = parser.parse_args()
    component = (AO / "RimWorld/AtmosphereMapComponent.cs").read_text(encoding="utf-8-sig")
    engine = (AO / "Simulation/LocalAtmosphereEngine.cs").read_text(encoding="utf-8-sig")
    api = (AO / "RimWorld/AtmosphereInterface.cs").read_text(encoding="utf-8-sig")
    source = block(component, "public sealed class ContinuousSource : IExposable")
    fields = source[:source.index("public void ExposeData()")].replace(" : IExposable", "") + "}"
    drain = block(component, "private void DrainExternalIncomingDeltasUnsafe(")
    # Keep thermal mix, moisture and mist in their original order.
    moist = drain[drain.index("int size = engine.Size;"):
                  drain.index("float[] gt = incomingGroundTemperatureDeltas;")]
    wind = drain[drain.index("float[] vx = incomingVelocityXDeltas;"):
                 drain.index("float[] pr = incomingPressureDeltas;")]
    o2 = drain[drain.index("float[] oxygen = incomingOxygenDeltas;"):
               drain.index("// Held explosion inputs wait")]
    parts = ["using System; using System.IO; using System.Collections.Generic;",
             block(api, "public struct AtmosphereSourceRates"), block(api, "public struct AtmosphereDeltas"),
             "partial class Cases {", fields,
             "void DrainExternalIncomingDeltasUnsafe() { lock (incomingDeltasLock) {" + moist + wind + o2 + "} }"]
    for sig in ("internal int RegisterContinuousSource(", "internal bool UpdateContinuousSource(", "internal bool UnregisterContinuousSource(",
                "private void ApplyContinuousSourcesUnsafe(", "private void FlushContinuousIntervalToQueues(",
                "internal void EnqueueTemperatureExternalDelta(", "internal void EnqueueMoistureExternalDelta(",
                "private void DrainIncomingTemperatureDeltasUnsafe(", "private static void EnsureBufferLocked(",
                "private void EnsureIncomingTemperatureDeltaBufferLocked(", "private static bool IsFinite(",
                "private static bool AreSourceRatesFinite(", "private static AtmosphereSourceRates CanonicalZeroRates(", "private int DrainBoundedIncoming(", "private void RequireBoundedRateTargets(",
                "private void RequireBoundedIncomingTargets(", "private void RequireBoundedTarget(",
                "private sealed class BoundedWindInputs", "private BoundedWindInputs CaptureBoundedWind(",
                "internal void EnqueueVelocityExternalDelta(", "internal void EnqueueOxygenExternalDelta(",
                "internal void EnqueueExternalDeltas("):
        parts.append(block(component, sig))
    plants = (AO / "Plants/SoilWaterMapComponent.cs").read_text(encoding="utf-8-sig")
    inputs = (AO / "RimWorld/AtmosphereMapComponent.Plants.cs").read_text(encoding="utf-8-sig")
    parts += [block(inputs, "internal void EnqueuePlantFluxBatch("), "partial class PlantClock {"]
    for name in ("FluxIntervalTicks", "BreathIntervalTicks"):
        start = plants.index("public const int " + name)
        parts.append(plants[start:plants.index(";", start) + 1])
    parts += [block(plants, "private void ApplyFluxes("), "}"]
    projection = (AO / "Simulation/LocalAtmosphereEngine.PendingProjection.cs").read_text(encoding="utf-8-sig")
    projection = block(projection, "public sealed partial class LocalAtmosphereEngine")
    parts.append("} partial class Engine {")
    parts.append("float[] wallLeakVolume, thermalExpansion; bool wallLeakAny, thermalExpansionAny;")
    parts.append(projection[projection.index("{")+1:-1])
    partial = (AO / "Simulation/LocalAtmosphereEngine.PausedOxygen.cs").read_text(encoding="utf-8-sig")
    parts.append(partial[partial.index("        internal float PausedOxygenResidual"):partial.index("\n    }\n}", partial.index("internal float PausedOxygenResidual"))])
    for signature in ("public void AddOxygenPercent(", "internal void MixOxygenPercent(",
                      "internal void EnsureOxygenResiduals(", "private void StoreOxygenPercent(",
                      "private static byte QuantizeOxygen(", "private static byte ClampOxygenPercent("):
        parts.append(block(engine, signature))
    for field in ("Temperature", "Moisture", "Divergence"):
        parts.append(block(engine, f"public void Apply{field}Deltas(float[] deltas, float scale)"))
    parts.append("}")
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        reference = ""
        constants = "RW17"
        if args.scribe:
            dll = (args.scribe / "Assembly-CSharp.dll").resolve(strict=True)
            unity = dll.with_name("UnityStubs.dll").resolve(strict=True)
            constants += ";RW17_SCRIBE"
            reference = f'''<ItemGroup><Reference Include="Assembly-CSharp"><HintPath>{escape(str(dll))}</HintPath></Reference>
    <Reference Include="UnityStubs"><HintPath>{escape(str(unity))}</HintPath></Reference>
  </ItemGroup>'''
            (folder / "PendingScribe.cs").write_bytes((HERE / "PendingScribe.cs").read_bytes())
        (folder / "Sources.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>7.3</LangVersion>
    <StartupObject>Cases</StartupObject>
    <DefineConstants>{constants}</DefineConstants>
  </PropertyGroup>
  {reference}
</Project>""")
        # Reuse the same detached gas receipt as the transfer suite.
        transfer = HERE.parent / "Transfer"
        queue = (transfer / "QueueCases.cs").read_text(encoding="utf-8")
        line = (transfer / "Cases.cs").read_text(encoding="utf-8")
        # Use the same bounded solver and thermal fixture as --bounded-gap.
        for item in ET.parse(HERE.parent / "ElapsedTime.csproj").iter("Compile"):
            path = HERE.parent / item.attrib["Include"]
            if path.name not in {"BoundaryGas.cs", "DuctNetwork.cs"}:
                (folder / path.name).write_bytes(path.read_bytes())
        history = (transfer / "CheckpointCases.cs").read_text(encoding="utf-8")
        gas = ["using System; using System.Linq; using System.Collections.Generic;",
               "using AtmosphereOverhaul.Simulation;",
               "partial class Cases {",
               block(history, "static DuctNetwork StoppedBranch("),
               block(line, "static DuctNetwork Line("), block(queue, "static DuctGasStep SnapshotGasStep("),
               block(queue, "static (DuctNetwork graph, BoundedDuctCycle cycle, DuctGasStep step) QueueTrial("),
               block(queue, "static void DrainQueue("), "}"]
        (folder / "Gas.cs").write_text("\n".join(gas), encoding="utf-8")
        for name in ("DuctNetwork.cs", "DuctNetwork.BoundedMigration.cs", "DuctNetwork.BoundedCheckpoint.cs",
                     "DuctDeliveries.cs", "BoundedDuctCycle.cs"):
            source = (AO / "Simulation" / name).read_text(encoding="utf-8-sig")
            (folder / name).write_text("#define RW17\n" + source, encoding="utf-8")
        codec = (AO / "RimWorld/AtmosphereMapComponent.IntervalInputs.cs").read_text(encoding="utf-8-sig")
        offers = (AO / "RimWorld/AtmosphereMapComponent.IntervalOffers.cs").read_text(encoding="utf-8-sig")
        oxygen_ops = (AO / "RimWorld/AtmosphereMapComponent.OxygenOperations.cs").read_text(encoding="utf-8-sig")
        parts.append(block(oxygen_ops, "public sealed partial class AtmosphereMapComponent")
                     .replace("public sealed partial class AtmosphereMapComponent", "partial class Cases"))
        (folder / "Legacy.cs").write_text("#define RW17\n#define RW17\n" +
                                         "\n".join(parts), encoding="utf-8")
        vent = (AO / "RimWorld/AtmosphereMapComponent.RecoveryVent.cs").read_text(encoding="utf-8-sig")
        (folder / "Receipts.cs").write_text(
            "using System; using System.Collections.Generic; using System.Globalization; using System.Linq; "
            "using System.Text; using System.Threading; partial class Cases {\n" +
            "bool heldExplosion; // owned by AtmosphereMapComponent.RecoveryFallback.cs\n" +
            block(vent, "private bool ReceivesOffer(") +
            "\n}", encoding="utf-8")
        pending = (AO / "RimWorld/AtmosphereMapComponent.PendingOffers.cs").read_text(encoding="utf-8-sig")
        (folder / "Pending.cs").write_text(
            pending[pending.index("using System;"):pending.index("namespace AtmosphereOverhaul")] +
            "partial class Cases {\n" + pending[pending.index("        private const int PendingMagic"):pending.rindex("\n    }")] +
            "\n}", encoding="utf-8")
        movers = (AO / "RimWorld/AtmosphereMapComponent.AirMovers.cs").read_text(encoding="utf-8-sig")
        vent_history = (AO / "Simulation/RecoveryVentHistory.cs").read_text(encoding="utf-8-sig")
        (folder / "RecoveryVentHistory.cs").write_text("#define RW17\n" + vent_history, encoding="utf-8")
        (folder / "Offers.cs").write_text(
            "#define RW17\nusing System; using System.Linq; using System.Collections.Generic; partial class Cases {\n" +
            offers[offers.index("        private sealed class IntervalOffers"):offers.rindex("\n    }")] +
            movers[movers.index("        private int[] mixQueue"):movers.index("        internal void SubmitVolumeAtTemperature")] +
            block(movers, "private void MixReleasedGasCore(") + block(movers, "private void MixVisit(") +
            block(movers, "private void PreparePointVolumes()") +
            block(movers, "internal void SubmitVolumeAtTemperature(") + "\n}", encoding="utf-8")
        (folder / "Codec.cs").write_text(
            codec[codec.index("using System;"):codec.index("using Verse;")] +
            "partial class Cases {\n" + codec[codec.index("        const int PartialInterval"):codec.rindex("\n    }")] + "\n}",
            encoding="utf-8")
        for name in ("Cases.cs", "SealedCut.cs", "PartialWindow.cs", "IncomingTargets.cs", "BoundedWind.cs", "OrderedInputs.cs",
                     "Recovery.cs", "OfferCases.cs", "PendingSave.cs", "OxygenSave.cs", "PlantClock.cs",
                 "SourceChannels.cs"):
            (folder / name).write_bytes((HERE / name).read_bytes())
        clock = (AO / "RimWorld/AtmosphereMapComponent.NormalRecovery.cs").read_text(encoding="utf-8-sig")
        section = (AO / "RimWorld/AtmosphereMapComponent.PendingEnvironment.cs").read_text(encoding="utf-8-sig")
        walls = (AO / "Simulation/LocalAtmosphereEngine.WallLeak.cs").read_text(encoding="utf-8-sig")
        compressible = (AO / "Simulation/LocalAtmosphereEngine.Compressible.cs").read_text(encoding="utf-8-sig")
        color = (AO / "RimWorld/AtmosphereColorUtility.cs").read_text(encoding="utf-8-sig")
        standard = next(line for line in color.splitlines() if "const float StandardPressurePascals =" in line)
        pressure = [
            "using System; using System.IO; using System.Text; using System.Threading.Tasks;",
            "partial class Cases { sealed partial class ProjectionDebtEngine {",
            "static class AtmosphereColorUtility {" + standard + "}",
            walls[walls.index("public sealed class WallLeakPairs"):walls.rindex("\n    }")],
            compressible[compressible.index("private float[] thermalExpansion, thermalStep;"):
                         compressible.index("private void RefreshComponentMeanKelvin(")],
            block(compressible, "private void RefreshComponentMeanKelvin("),
            block(compressible, "private void NoteThermalExpansion("),
            block(compressible, "private void AddThermalExpansionSources("),
            block(engine, "private void CompressibleSetupPass("),
            block(engine, "public void ApplyTemperatureDeltas(float[] deltas, float scale)"),
            projection[projection.index("{")+1:-1], "} }"]
        (folder / "ProjectionSources.cs").write_text("\n".join(pressure), encoding="utf-8")
        (folder / "ProjectionDebt.cs").write_bytes((HERE / "ProjectionDebt.cs").read_bytes())
        builder = (AO / "RimWorld/WallLeakBuilder.cs").read_text(encoding="utf-8-sig")
        wall_limit = next(line for line in builder.splitlines() if "const int MaxWallCells =" in line)
        plant_clock = next(line for line in component.splitlines() if "const int PlantStatsRebuildIntervalTicks =" in line)
        (folder / "PendingEnvironment.cs").write_text(
            section[section.index("using System;"):section.index("using UnityEngine;")] +
            "static class WallLeakBuilder { " + wall_limit + " }\npartial class Cases {\n" + plant_clock + "\n" + block(walls, "public sealed class WallLeakPairs") +
            block(clock, "private sealed class NormalRecovery").replace("LocalAtmosphereEngine.WallLeakPairs", "WallLeakPairs") +
            block(clock, "private sealed class RecoverySample").replace("LocalAtmosphereEngine.WallLeakPairs", "WallLeakPairs") +
            # The detached receiver has no map: drop the RW17 vent-history replay.
            drop_vents(section[section.index("        private const int EnvironmentMagic"):section.rindex("\n    }")]).replace(
                "LocalAtmosphereEngine.WallLeakPairs", "WallLeakPairs") + "\n}", encoding="utf-8")
        (folder / "EnvironmentCases.cs").write_bytes((HERE / "EnvironmentCases.cs").read_bytes())
        env = os.environ.copy()
        env.pop("AO_SOURCES_PAUSED_BRANCH", None)
        env.pop("AO_SOURCES_PENDING_V5", None)
        if args.pending_v5:
            owner, = ET.parse(args.pending_v5).findall(".//aoDuctInterval/..")
            for key in ("aoDuctInterval", "aoDuctHistory", "aoDuctDelivery"):
                (folder / key).write_text(owner.findtext(key), encoding="ascii")
            decoder = zlib.decompressobj(-zlib.MAX_WBITS)
            oxygen = decoder.decompress(base64.b64decode(owner.findtext("engineOxygenPercentDeflate")), 62501)
            if len(oxygen) != 62500 or not decoder.eof or decoder.unused_data:
                raise ValueError("Invalid pending oxygen grid")
            (folder / "pending-oxygen.bin").write_bytes(oxygen)
            env["AO_SOURCES_PENDING_V5"] = str(folder)
        if args.paused_branch:
            owner, = ET.parse(args.paused_branch).findall(".//aoDuctInterval/..")
            interval = base64.b64decode(owner.findtext("aoDuctInterval"), validate=True)
            decoder = zlib.decompressobj(-zlib.MAX_WBITS)
            oxygen = decoder.decompress(base64.b64decode(owner.findtext("engineOxygenPercentDeflate")), 62501)
            if len(oxygen) != 62500 or not decoder.eof or decoder.unused_data or not 40 < len(interval) <= 750113:
                raise ValueError("Unexpected checkpoint size or oxygen data")
            (folder / "oxygen.bin").write_bytes(oxygen)
            (folder / "interval.bin").write_bytes(interval)
            env["AO_SOURCES_PAUSED_BRANCH"] = str(folder)
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(folder)],
                       check=True, env=env, cwd=folder)


if __name__ == "__main__":
    main()
