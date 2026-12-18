# SPDX-License-Identifier: GPL-3.0-only
"""Classify actual publish assets and verify their licensing/provenance."""
import base64
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import xml.etree.ElementTree as ET
import zipfile

from prepare_inputs import ROOT, SPEC, digest

VERSION = "1.0.0-local.3"
SOURCE = f"CurveAlign-{VERSION}-source.zip"
CLI = "third_party/ryzen-smu-cli"
PROJECTS = {
    "desktop": ("src/CurveAlign.App", "CurveAlign"),
    "sensor-helper": ("src/CurveAlign.SensorHelper", "CurveAlign.SensorHelper"),
    "workload-helper": ("src/CurveAlign.WorkloadHelper", "CurveAlign.WorkloadHelper"),
    CLI: (CLI, "ryzen-smu-cli"),
}
NOTICE_FILES = ("Apache-2.0.txt", "HidSharp.txt", "CrystalDiskInfo-MIT.txt", "MPL-2.0.txt",
                "LGPL-2.1.txt", "InpOut.txt", "DotNet-MIT.txt", "Microsoft-MIT.txt",
                "DotNet-Host-ThirdParty.txt", "Device-IDs.txt", "LibreHardwareMonitor.txt")
DOCS = ("README.md", "README.en.md", "LICENSE", "CHANGELOG.md", "CHANGELOG.en.md",
        "THIRD_PARTY_NOTICES.md", "SOURCE-ACCESS.md", "HISTORY.md", "docs/SECURITY.md", "docs/CONTRIBUTING.md")
MPL = {"BlackSharp.Core", "DiskInfoToolkit", "LibreHardwareMonitorLib", "RAMSPDToolkit-NDD"}
ALLOWED = dict.fromkeys(MPL, "MPL-2.0")
ALLOWED.update(dict.fromkeys(["Microsoft.Data.Sqlite.Core", "System.CommandLine", "System.CodeDom",
                              "System.Management", "System.Diagnostics.EventLog", "System.IO.Ports",
                              "System.ServiceProcess.ServiceController"], "MIT"))
ALLOWED.update({"SQLitePCLRaw." + part: "Apache-2.0" for part in
                ["bundle_e_sqlite3", "core", "lib.e_sqlite3", "provider.e_sqlite3"]})
ALLOWED["HidSharp"] = "Apache-2.0"
FORBIDDEN = {".exe", ".sys", ".dll", ".zip", ".tar", ".gz", ".lib", ".so", ".pdb", ".bin", ".msi",
             ".snk", ".key", ".pem", ".pfx", ".rpm", ".nupkg", ".sqlite3", ".db", ".bundle", ".7z"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def encode(obj):
    return (json.dumps(obj, sort_keys=True, indent=2, ensure_ascii=False) + "\n").encode()


def safe(path):
    p = PurePosixPath(path)
    require(p.as_posix() == path and not p.is_absolute() and ".." not in p.parts and
            "\\" not in path and ":" not in path and all(x.strip() == x and not x.endswith(".") for x in p.parts), f"Invalid path {path}")


def zipped(items):
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w") as archive:
        for path, data in sorted(items.items()):
            safe(path)
            entry = zipfile.ZipInfo(path)
            entry.create_system = 3
            entry.external_attr = 0o100644 << 16
            archive.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    return stream.getvalue()


def unpack(data):
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        require(len(z.infolist()) < 4000 and sum(x.file_size for x in z.infolist()) < 256 * 1024**2,
                "Unexpected archive size")
        require(len(set(x.casefold() for x in z.namelist())) == len(z.namelist()), "Duplicate path")
        for x in z.infolist():
            safe(x.filename)
            require(not x.is_dir() and (x.external_attr >> 28) != 10, f"Unexpected entry {x.filename}")
        return {k: z.read(k) for k in z.namelist()}


def source_inventory():
    path = ROOT / "scripts/source-files.txt"
    entries = path.read_text(encoding="utf-8").splitlines()
    require(entries == sorted(set(entries)), "Duplicate or unsorted source list")
    if (ROOT / ".git").exists():
        tracked = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode().strip("\0").split("\0")
        require(sorted(tracked) == entries, "Reconcile scripts/source-files.txt with git ls-files")
    contents = {}
    for entry in entries:
        safe(entry)
        p = ROOT / entry
        require(p.is_file() and not p.is_symlink() and p.resolve().is_relative_to(ROOT), entry)
        data = p.read_bytes()
        if entry == "src/CurveAlign.App/Assets/logo.ico":
            require(data.startswith(b"\x00\x00\x01\x00"), f"Invalid icon: {entry}")
        elif entry in {"src/CurveAlign.App/Assets/logo.png", "docs/images/curvealign-zh.png",
                       "docs/images/curvealign-en.png"}:
            require(data.startswith(b"\x89PNG\r\n\x1a\n") and data.endswith(bytes.fromhex("49454E44 AE426082")),
                    f"Invalid image: {entry}")
        else:
            require(not (set(p.relative_to(ROOT).parts) &
                         {".git", ".inputs", "dist", "local-backends", "obj", "bin", "logs", ".env"})
                    and p.suffix.lower() not in FORBIDDEN and not data.startswith((b"MZ", b"PK\x03\x04"))
                    and b"\x00" not in data and not re.search(rb"winio32\.(dll|sys)", data, re.I),
                    f"Unexpected source asset: {entry}")
            data.decode("utf-8-sig")
        contents[entry] = data
    return contents


def validate_resources(resources):
    expected = {key: value["modules"] for key, value in SPEC["modules"].items()}
    expected["sensor-helper/DiskInfoToolkit.dll"] = SPEC["data"]
    for key, value in expected.items():
        require(resources.get(key) == value, f"Unreviewed resources: {key}")
    for path, found in resources.items():
        for name in found:
            if name.lower().endswith((".sys", ".exe", ".dll", ".zip", ".bin", ".gz")):
                require(name in expected.get(path, {}), f"Unclassified nested file in {path}: {name}")


def check_framework(files, exe):
    runtime = json.loads(files[exe + ".runtimeconfig.json"])["runtimeOptions"]
    frameworks = runtime.get("frameworks") or [runtime["framework"]]
    require(runtime["tfm"] == "net10.0" and all(v["version"].startswith("10.") for v in frameworks)
            and {x["name"] for x in frameworks} == ({"Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"}
                 if exe == "CurveAlign" else {"Microsoft.NETCore.App"}), f"Unexpected framework {exe}")


def record_packages(area, files, ledger, notices, build_root):
    folder, exe = PROJECTS[area]
    check_framework(files, exe)
    deps = json.loads(files[exe + ".deps.json"])
    target = deps["runtimeTarget"]["name"]
    require(target.endswith("/win-x64") and "v10.0" in target, target)
    assets = json.loads((build_root / folder / "obj/project.assets.json").read_bytes().decode("utf-8-sig"))
    owned = {exe + ext for ext in (".dll", ".deps.json", ".runtimeconfig.json")}
    if area != "desktop":
        owned.add(exe + ".exe")
    else:
        owned.update({"CurveAlign.Core.dll", "CurveAlign.Calculation.Engine.dll",
                      "CurveAlign.Infrastructure.dll", "en/CurveAlign.resources.dll"})
    if area == CLI:
        owned.update({"ZenStates-Core.dll", "inpoutx64.dll"})
        require(digest(files["inpoutx64.dll"]) == SPEC["inputs"]["inpoutx64.dll"]["sha256"], "InpOut mismatch")
    for key, info in deps["targets"][target].items():
        if deps["libraries"][key]["type"] != "package":
            continue
        names = [path for group in ("runtime", "native") for path in info.get(group, {})]
        if not names:
            continue
        package, version = key.split("/")
        require(package in ALLOWED, f"No license decision for {key}")
        meta = assets["libraries"][key]
        base = next(Path(root) / meta["path"] for root in assets["packageFolders"]
                    if (Path(root) / meta["path"]).is_dir())
        spec = ET.parse(next(base.glob("*.nuspec")))
        repo = spec.find(".//{*}repository")
        lic = spec.findtext(".//{*}license")
        if package == "HidSharp" and lic == "LICENSE.txt":
            require((base / lic).read_bytes() == (ROOT / "notices/HidSharp.txt").read_bytes(), lic)
            lic = "Apache-2.0"
        require(lic == ALLOWED[package], f"License changed: {key}")
        archive = next(base.glob("*.nupkg")).read_bytes()
        sha = base64.b64encode(hashlib.sha512(archive).digest()).decode()
        require(sha == SPEC["packages"].get(key), f"Unreviewed package bytes: {key}")
        content_hash = json.loads((base / ".nupkg.metadata").read_bytes())["contentHash"]
        require(content_hash == meta["sha512"], f"Package content mismatch: {key}")
        row = ledger.setdefault(key, dict(license=lic, archive_sha512=sha, content_hash=content_hash, files={},
            copyright=spec.findtext(".//{*}copyright", ""), source=repo.attrib if repo is not None else {},
            url="https://www.nuget.org/packages/" + key))
        with zipfile.ZipFile(io.BytesIO(archive)) as z:
            for name in names:
                item = PurePosixPath(name).name
                require(item not in owned and z.read(name) == files[item], f"Asset mismatch: {area}/{name}")
                owned.add(item)
                row["files"][area + "/" + item] = dict(asset=name, sha256=digest(files[item]))
            for name in z.namelist():
                if re.match(r"^(license|copying|notice|third[-_]party[-_]notices)", name, re.I):
                    notices["notices/nuget/" + key + "/" + name] = z.read(name)
        if package in MPL:
            require(row["source"]["commit"] in (ROOT / "SOURCE-ACCESS.md").read_text(encoding="utf-8"),
                    f"Missing source location for {key}")
    require(set(files) == owned, f"Unclassified or missing assets: {area} {sorted(set(files) ^ owned)}")
