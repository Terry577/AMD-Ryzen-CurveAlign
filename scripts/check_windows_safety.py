# SPDX-License-Identifier: GPL-3.0-only
"""Run the Windows executor against in-memory ports and a disposable local database."""
import ctypes
from pathlib import Path
import subprocess
import sys
import tempfile

from distribution import ROOT, source_inventory


PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AssemblyName>CurveAlign.Tests</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../fixture/src/CurveAlign.App/CurveAlign.App.csproj" />
  </ItemGroup>
</Project>
"""


def run(scratch):
    sources = source_inventory()
    for name, content in sources.items():
        if name.startswith(("src/", "data/")) or "/" not in name:
            path = scratch / "fixture" / name
            path.parent.mkdir(exist_ok=True, parents=True)
            path.write_bytes(content)

    # Keep production paths immutable. The harness checks the new empty root
    # before it opens SQLite or applies any ACLs.
    paths = scratch / "fixture/src/CurveAlign.Infrastructure/Persistence/LocalPaths.cs"
    source = paths.read_text(encoding="utf-8")
    root = "Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)"
    if source.count(root) != 1:
        raise RuntimeError("Cannot isolate LocalPaths.Root")
    paths.write_text(source.replace(root, 'Path.Combine(AppContext.BaseDirectory, "synthetic")'),
                     encoding="utf-8")
    test = scratch / "test"
    test.mkdir()
    project = test / "test.csproj"
    project.write_text(PROJECT, encoding="utf-8")
    (test / "Program.cs").write_bytes(sources["scripts/WindowsSafety.cs"])
    # Use only the NuGet cache populated by the locked solution restore.
    empty = scratch / "empty"
    empty.mkdir()
    subprocess.run(["dotnet", "build", str(project), "-c", "Release", "--source", str(empty),
                    "-p:NuGetAudit=false", "--disable-build-servers"], cwd=ROOT, check=True, timeout=240)
    app = test / "bin/Release/net10.0-windows/win-x64/CurveAlign.Tests.exe"
    subprocess.run([str(app)], cwd=test, check=True, timeout=180)


if __name__ == "__main__":
    if sys.platform != "win32" or not ctypes.windll.shell32.IsUserAnAdmin():
        sys.exit("Run on Windows as administrator for the disposable database ACLs.")
    with tempfile.TemporaryDirectory(prefix="ca-test-") as temporary:
        run(Path(temporary))
