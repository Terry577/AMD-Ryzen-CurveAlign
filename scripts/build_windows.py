# SPDX-License-Identifier: GPL-3.0-only
"""Build the framework-dependent Windows x64 distribution with corresponding source."""
import argparse
import json
import shutil
from pathlib import Path
import subprocess
import tempfile

import check_offline
from distribution import (DOCS, PROJECTS, ROOT, SOURCE, VERSION, digest, encode, record_packages,
                          require, source_inventory, validate_resources, zipped)
from prepare_inputs import CACHE, SPEC, prepare


def dotnet(root, *arguments, capture=False):
    return subprocess.run(["dotnet", *map(str, arguments)], cwd=root, check=True,
                          stdout=subprocess.PIPE if capture else None).stdout


def publish(root, project, destination, *options):
    dotnet(root, "publish", project, "-c", "Release", "-r", "win-x64", "--self-contained", "false",
           "--no-restore", "-p:DebugType=None", "-p:DebugSymbols=false", "-o", destination, *options)


def files(folder):
    return {p.relative_to(folder).as_posix(): p.read_bytes() for p in sorted(folder.rglob("*")) if p.is_file()}


def build(stage, offline, fetch):
    check_offline.source_check()
    source = source_inventory()
    prepare(fetch)
    # Never reuse an IDE, test, or previous publish's bin/obj. Compile the exact files we ship.
    root = stage / "source"
    for name, data in source.items():
        path = root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    inputs = root / ".inputs"
    inputs.mkdir()
    for name in ("RyzenSMU.bin", "AMDFamily17.bin"):
        shutil.copyfile(CACHE / name, inputs / name)
    restore = ["--locked-mode"]
    if offline:
        local = stage / "empty-feed"
        local.mkdir()
        restore += ["--source", str(local), "-p:NuGetAudit=false"]
    for project in ("CurveAlign.sln", "third_party/ryzen-smu-cli", "scripts/Inspect"):
        dotnet(root, "restore", project, *restore)
    dotnet(root, "build", "scripts/Inspect", "--no-restore", "-c", "Release")
    parts = stage / "components"
    for name, (project, _) in PROJECTS.items():
        if name != "desktop":
            publish(root, project, parts / name)
    resources = json.loads(dotnet(root, "scripts/Inspect/bin/Release/net10.0/Inspect.dll", parts, capture=True))
    validate_resources(resources)
    entries = files(parts)
    manifest = [{"path": k, "length": len(v), "sha256": digest(v)} for k, v in sorted(entries.items())]
    entries["components.manifest.json"] = encode(
        {"schema_version": 2, "framework": "net10.0-windows", "files": manifest})
    bundle = stage / "components.zip"
    bundle.write_bytes(zipped(entries))
    desktop = stage / "desktop"
    publish(root, "src/CurveAlign.App", desktop, "-p:IncludeNativeLibrariesForSelfExtract=true",
            f"-p:ComponentBundlePath={bundle}")
    require({p.name for p in desktop.iterdir()} == {"CurveAlign.exe"}, "Unexpected desktop layout")
    exe = (desktop / "CurveAlign.exe").read_bytes()
    groups = check_offline.package_check(exe)
    # Check the same manifest names Settings reads from the bundled desktop assembly.
    inspection = stage / "desktop-resources"
    inspection.mkdir()
    (inspection / "CurveAlign.dll").write_bytes(groups["desktop"]["CurveAlign.dll"])
    desktop_resources = json.loads(dotnet(root, "scripts/Inspect/bin/Release/net10.0/Inspect.dll",
                                          inspection, capture=True))["CurveAlign.dll"]
    for document in ("CHANGELOG.md", "CHANGELOG.en.md"):
        require(desktop_resources.get("CurveAlign." + document) == digest(source[document]),
                f"Missing or stale embedded changelog: {document}")
    for members in groups.values():
        for name, data in members.items():
            if name.startswith(("CurveAlign", "ryzen-smu-cli", "ZenStates-Core")):
                for folder in (ROOT, root, Path.home()):
                    for encoding in ("utf-8", "utf-16le"):
                        require(str(folder).encode(encoding) not in data, f"Local build path in {name}")
    output = {k: v for k, v in source.items() if k in DOCS or k.startswith(("docs/", "notices/"))}
    for name in ("third_party/Arca.LICENSE", "third_party/ZenStates-Core/LICENSE"):
        output["notices/" + name] = source[name]
    for name in ("scripts/prepare_legacy.py", "data/legacy-inputs.json", "scripts/inputs.json"):
        output[name] = source[name]
    output["restore_backup.py"] = source["scripts/restore_backup.py"]
    output["CurveAlign.exe"] = exe
    output["CurveAlign.exe.sha256"] = (digest(exe) + "  CurveAlign.exe\n").encode()
    ledger = {}
    for area, members in groups.items():
        record_packages(area, members, ledger, output, root)
    require(set(ledger) == set(SPEC["packages"]), "Reconcile the approved package list")
    output["dependencies.json"] = encode(ledger)
    output["resources.json"] = encode(resources)
    output["files.json"] = encode(check_offline.entry_hashes(groups))
    output[SOURCE] = zipped(source)
    output["manifest.json"] = encode({k: digest(v) for k, v in output.items()})
    candidate = zipped(output)
    check_offline.verify_release(candidate)
    print(f"Verified {len(ledger)} package versions, {sum(len(r['files']) for r in ledger.values())} assets")
    return candidate, output[SOURCE]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--fetch", action="store_true", help="Fetch missing pinned inputs during build")
    mode.add_argument("--offline", action="store_true", help="Use the populated local cache without NuGet feeds")
    parser.add_argument("--output", type=Path, default=ROOT / f"dist/CurveAlign-{VERSION}-win-x64.zip")
    args = parser.parse_args()
    output = args.output.resolve()
    require(output.name != SOURCE and output.suffix == ".zip", "Expected a distinct .zip output")
    with tempfile.TemporaryDirectory(prefix="curvealign-") as scratch:
        package, source = build(Path(scratch), args.offline, args.fetch)
    output.parent.mkdir(parents=True, exist_ok=True)
    for file, contents in ((output, package), (output.with_name(SOURCE), source)):
        file.write_bytes(contents)
        file.with_suffix(".zip.sha256").write_text(digest(contents) + "  " + file.name + "\n", encoding="utf-8")
        print(digest(contents), file.name)


if __name__ == "__main__":
    main()
