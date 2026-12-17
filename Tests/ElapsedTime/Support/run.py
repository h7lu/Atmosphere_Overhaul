"""Run the real geometry and bounded support checks with detached map inputs."""
from pathlib import Path
from tempfile import TemporaryDirectory
import subprocess


HERE = Path(__file__).resolve().parent
SIM = HERE.parents[2] / "1.6/Source/AtmosphereOverhaul/Simulation"


def main():
    enclosures = (SIM / "LocalAtmosphereEngine.Enclosures.cs").read_text(encoding="utf-8-sig")
    geometry, delimiter, _ = enclosures.partition("        private float[] coarseP")
    if not delimiter or "internal void RequireBoundedSupportBudget(" not in geometry:
        raise ValueError("bounded geometry section changed")
    with TemporaryDirectory() as tmp:
        path = Path(tmp)
        (path / "Enclosures.cs").write_text(geometry + "    }\n}\n", encoding="utf-8")
        (path / "Cases.cs").write_bytes((HERE / "Cases.cs").read_bytes())
        for name in ("AffineCycleAdmission", "AffineCycleFence", "GuardedPortBlock"):
            (path / f"{name}.cs").write_bytes((SIM / f"{name}.cs").read_bytes())
        (path / "Support.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>
          <OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings>
          <TargetFramework>net10.0</TargetFramework><NoWarn>CS0649</NoWarn><DefineConstants>AO_B10_BOUNDED</DefineConstants>
          </PropertyGroup></Project>""", encoding="utf-8")
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(path)], check=True)


if __name__ == "__main__":
    main()
