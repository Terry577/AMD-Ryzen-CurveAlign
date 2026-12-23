# SPDX-License-Identifier: GPL-3.0-only
"""Regression guard for first-party source, .NET 10 single-file app and bundled helpers."""
import argparse
import json
from pathlib import Path
import posixpath
import re
import struct
import zlib

from distribution import (APP_ID, CLI, DLL, DOCS, EXE, NOTICE_FILES, PROJECTS, SOURCE, VERSION,
                          check_framework, digest, require, safe, source_inventory, unpack,
                          validate_resources)

ROOT = Path(__file__).resolve().parent.parent
BUNDLE = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
FORBIDDEN = (
    "System.Net.", "Windows.Networking",
    "WebClient", "WebRequest", "HttpClient", "TcpClient", "UdpClient", "WinHttp",
    "wininet.dll", "ws2_32.dll", "urlmon.dll", "InternetOpen", "DownloadString",
    "MachineGuid", "device_id", "activation_code", "license_key", "access_tier", "upload_pending",
    "productionpublickey", "productionkeyid", "telemetry_consent", "version_disabled",
    "administrator_cancelled", "entitlement_revoked", "SessionAssignment", "VersionPolicy", "Win32_BaseBoard", "Win32_ComputerSystemProduct", "DeviceIdentityProvider",
    "SessionExpired", "ClientAccessClient", "ClientVersionPolicy", "ClientDiagnostic", "ProductEdition", "LicenseActivation", "LicensedStartup", "CommunityGuard", "EditionBadge",
    "AccessTier", "DeviceRequestSigner", "ServerResponseVerifier", "EntitlementRevoked",
    "AdministratorCancelled", "VersionDisabled", "AuthorizationHeader", "TelemetryConsent",
    "UploadHardwareDataRequested", "RemoteCalculation", "ClientAccessPolicy", "CurveAlign.Cloud",
    "CurveAlign.Compute", "Infrastructure.Cloud", "LicenseKey", "Bearer ", "DeviceId",
    "BEGIN PRIVATE KEY", "BEGIN RSA PRIVATE KEY", "BEGIN OPENSSH PRIVATE KEY",
    "授权码", "上传硬件", "云端计算", "续费", "激活码",
)
PATTERNS = tuple((word, word.lower().encode(), word.lower().encode("utf-16le")) for word in FORBIDDEN)


def check_data(data, name):
    raw = data.lower()
    for word, narrow, wide in PATTERNS:
        if narrow in raw or wide in raw:
            raise ValueError(f"Review {word!r} in {name}")


def source_check():
    project = (ROOT / "src/CurveAlign.App/CurveAlign.App.csproj").read_text(encoding="utf-8")
    product = (ROOT / "src/CurveAlign.Core/ProductInfo.cs").read_text(encoding="utf-8")
    require(f"<Version>{VERSION}</Version>" in project and
            f'const string Version = "{VERSION}";' in product, "Desktop and distribution versions differ")
    require(f"<AssemblyName>{APP_ID}</AssemblyName>" in project and
            f'const string ExecutableName = "{EXE}";' in product and
            f'"{EXE}"' in (ROOT / "scripts/prepare_legacy.py").read_text(encoding="utf-8"),
            "Desktop, startup and compatibility installer names differ")
    count = 0
    for directory in ("src", "data"):
        for file in sorted((ROOT / directory).rglob("*")):
            if set(file.relative_to(ROOT).parts) & {"bin", "obj"}:
                continue
            if file.suffix not in {".cs", ".csproj", ".xaml", ".manifest", ".json"}:
                continue
            data = file.read_bytes()
            check_data(data, file.relative_to(ROOT))
            if file.name == "SensorService.cs" and not re.search(rb"IsNetworkEnabled\s*=\s*false\b", data):
                raise ValueError("Sensor network monitoring must stay disabled")
            # Allow platform and diagnostic switches only. New product-specific
            # symbols must not silently split the desktop into feature tiers.
            for condition in re.findall(rb"(?m)^[ \t]*#[ \t]*(?:if|elif)\b([^\r\n]*)", data):
                for symbol in re.findall(rb"[A-Za-z_]\w*", condition.partition(b"//")[0]):
                    if not re.fullmatch(rb"DEBUG|TRACE|RELEASE|WINDOWS|NET\d+_\d+(_OR_GREATER)?|true|false", symbol):
                        raise ValueError(f"Unexpected conditional symbol in {file}: {symbol!r}")
            for url in re.findall(rb'https?://[a-zA-Z0-9.-]+', data):
                if url not in (b"http://schemas.microsoft.com", b"http://schemas.openxmlformats.org",
                               b"http://www.w3.org"):
                    raise ValueError(f"Unexpected URL in {file}")
            count += 1
    print(f"Offline source checks passed: {count} files")


def bundle_files(data):
    pos = data.find(BUNDLE)
    if pos < 8:
        raise ValueError("No .NET single-file marker")
    cursor = struct.unpack_from("<Q", data, pos - 8)[0]

    def read(fmt):
        nonlocal cursor
        values = struct.unpack_from("<" + fmt, data, cursor)
        cursor += struct.calcsize("<" + fmt)
        return values

    def name():
        nonlocal cursor
        length = 0
        for shift in range(0, 35, 7):
            value, = read("B")
            length |= (value & 127) << shift
            if value < 128:
                cursor += length
                return data[cursor - length:cursor].decode("utf-8")
        raise ValueError("Invalid name")

    major, minor, entries = read("III")
    if (major, minor) != (6, 0) or not 1 <= entries <= 10000:
        raise ValueError("Unexpected .NET bundle format")
    name()
    read("QQQQQ")
    seen = set()
    for _ in range(entries):
        offset, size, packed, kind = read("QQQB")
        filename = name()
        safe(filename)
        if kind not in (1, 2, 3, 4, 5) or size > 128 * 1024**2 or offset + (packed or size) > len(data):
            raise ValueError(f"Invalid payload for {filename}")
        if filename in seen:
            raise ValueError("Duplicate bundled item")
        seen.add(filename)
        payload = data[offset:offset + (packed or size)]
        if packed:
            payload = zlib.decompress(payload, -15)
        if len(payload) != size:
            raise ValueError(f"Invalid assembly {filename}")
        yield filename, payload



def package_check(exe):
    desktop = dict(bundle_files(exe))
    app = desktop[DLL]
    end = app.rfind(b"PK\x05\x06")
    require(end >= 0, "Missing embedded component ZIP")
    size, start = struct.unpack_from("<II", app, end + 12)
    offset = end - size - start
    require(offset >= 0 and app[offset:offset + 4] == b"PK\x03\x04", "Invalid component archive")
    contents = unpack(app[offset:end + 22])
    manifest = json.loads(contents.pop("components.manifest.json"))
    require(manifest["schema_version"] == 2 and manifest["framework"] == "net10.0-windows", "Old component layout")
    expected = [{"path": p, "length": len(b), "sha256": digest(b)} for p, b in sorted(contents.items())]
    require(manifest["files"] == expected, "Component inventory or hash mismatch")
    groups = {area: {} for area in PROJECTS}
    groups["desktop"] = desktop
    for path, data in contents.items():
        area, name = path.rsplit("/", 1)
        require(area in groups and area != "desktop", f"Unexpected path {path}")
        groups[area][name] = data
    for area, (_, exe_name) in PROJECTS.items():
        check_framework(groups[area], exe_name)
        for name, data in groups[area].items():
            if name.startswith((APP_ID, "CurveAlign")) and name.endswith(".dll"):
                check_data(app[:offset] + app[end+22:] if name == DLL else data, name)
            require(not name.lower().endswith(".sys") and not name.lower().startswith(("inpout", "winio", "winring", "mono")),
                    f"Excluded file {name}")
    zen = groups[CLI]["ZenStates-Core.dll"].lower()
    for marker in ("inpout", "iodriver", "mapphystolin"):
        require(all(marker.encode(enc) not in zen for enc in ("ascii", "utf-16le")),
                f"Legacy I/O code in ZenStates-Core: {marker}")
    print(f"Verified {len(desktop)} host entries and {len(contents)} embedded files")
    return groups


def entry_hashes(groups):
    return {area + "/" + n: digest(b) for area, files in groups.items() for n, b in files.items()}


def verify_release(data):
    archive = unpack(data)
    expected = json.loads(archive.pop("manifest.json"))
    require({k: digest(v) for k, v in archive.items()} == expected, "Distribution hash mismatch")
    exe = archive[EXE]
    require(archive[EXE + ".sha256"].decode().split() == [digest(exe), EXE], "Executable hash or name mismatch")
    groups = package_check(exe)
    require(entry_hashes(groups) == json.loads(archive["files.json"]), "Wrong file inventory")
    validate_resources(json.loads(archive["resources.json"]))
    source = unpack(archive[SOURCE])
    require(source == source_inventory(), "Shipped source does not match checkout")
    documents = set(DOCS) | {"notices/" + name for name in NOTICE_FILES}
    documents.update(name for name in source if name.startswith("docs/"))
    for path in sorted(documents):
        require(archive[path] == source[path], f"Documentation or notice mismatch: {path}")
    # Ancillary scripts and upstream licenses have different locations in the ZIP.
    for dest, origin in {
        "restore_backup.py": "scripts/restore_backup.py",
        "scripts/prepare_legacy.py": "scripts/prepare_legacy.py",
        "data/legacy-inputs.json": "data/legacy-inputs.json",
        "scripts/inputs.json": "scripts/inputs.json",
        "notices/third_party/Arca.LICENSE": "third_party/Arca.LICENSE",
        "notices/third_party/ZenStates-Core/LICENSE": "third_party/ZenStates-Core/LICENSE",
    }.items():
        require(archive.get(dest) == source[origin], f"Missing or different release file: {dest}")
    for path in sorted(documents):
        if not path.endswith(".md"):
            continue
        text = source[path].decode("utf-8-sig")
        for link in re.findall(r"\]\(([^)]+)\)", text):
            if link.startswith(("https://", "http://", "mailto:", "#")):
                continue
            target = posixpath.normpath(posixpath.join(posixpath.dirname(path), link.split("#")[0]))
            require(target in source and target in archive, f"Broken documentation link: {path} -> {link}")
    for k in archive:
        if k != EXE and k != SOURCE:
            require(not k.lower().endswith((".dll", ".bin", ".exe", ".sys", ".zip", ".gz", ".msi"))
                    and not archive[k].startswith((b"MZ", b"PK\x03\x04")), f"Unexpected payload {k}")
    for key, package in json.loads(archive["dependencies.json"]).items():
        for file, item in package["files"].items():
            area, name = file.rsplit("/", 1)
            require(item["sha256"] == digest(groups[area][name]), key)
    print(f"Verified {len(source)} source files, notices and package hashes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("package", nargs="?", type=Path)
    args = parser.parse_args()
    source_check()
    if args.package:
        verify_release(args.package.read_bytes())
