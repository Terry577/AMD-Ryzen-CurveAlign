# SPDX-License-Identifier: GPL-3.0-only
"""Sign a reviewed CurveAlign ZIP on Windows or verify the final ZIP without a private key."""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from urllib.parse import urlsplit

import check_offline
from distribution import ROOT, SOURCE, VERSION, digest, encode, require, unpack, zipped

WINDOWS = f"CurveAlign-{VERSION}-win-x64.zip"
EXE = "CurveAlign.exe"

# Only constant PowerShell source enters -Command. File names and public identifiers are data.
VERIFY = r"""
$ErrorActionPreference = 'Stop'
$s = Get-AuthenticodeSignature -LiteralPath $env:CURVEALIGN_VERIFY_FILE
if ($s.Status -ne 'Valid' -or $s.SignatureType -ne 'Authenticode' -or
    $null -eq $s.TimeStamperCertificate -or $s.SignerCertificate.Thumbprint -ne $env:CURVEALIGN_VERIFY_CERT) {
    throw 'Expected a trusted, timestamped Authenticode signature from the selected publisher.'
}
Write-Output $s.SignerCertificate.Subject
"""


def powershell_signature(command, path, thumbprint="", *, capture=False):
    # A Python child of pwsh 7 inherits its module paths. Use only the matching
    # system modules in the Windows PowerShell process that checks the signature.
    home = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0"
    env = dict(os.environ, PSMODULEPATH=str(home / "Modules"),
               CURVEALIGN_VERIFY_FILE=str(path), CURVEALIGN_VERIFY_CERT=thumbprint)
    preamble = (r"Import-Module -Name ($PSHOME + '\Modules\Microsoft.PowerShell.Security"
                r"\Microsoft.PowerShell.Security.psd1') -ErrorAction Stop" + "\n")
    return subprocess.run([home / "powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                           preamble + command], env=env, check=True, stdout=subprocess.PIPE if capture else None)


def verify_signature(path, tool, thumbprint):
    subprocess.run([tool, "verify", "/pa", "/all", "/tw", path], check=True)
    powershell_signature(VERIFY, path, thumbprint)


def sign(path, args):
    options = ["/sm"] if args.machine_store else []
    subprocess.run([args.signtool, "sign", "/s", "My", *options, "/sha1", args.thumbprint,
                    "/fd", "SHA256", "/tr", args.timestamp_url, "/td", "SHA256", path], check=True)


def load_verified(package, expected):
    data = package.read_bytes()
    require(digest(data) == expected.lower(), "Package differs from the reviewed SHA-256")
    check_offline.source_check()
    check_offline.verify_release(data)
    return unpack(data)


def repack(contents, signed):
    require(signed != contents[EXE], "Signing did not change the executable")
    require(dict(check_offline.bundle_files(signed)) == dict(check_offline.bundle_files(contents[EXE])),
            "The bundled .NET payload changed during signing")
    updated = dict(contents)
    updated.pop("manifest.json")
    updated[EXE] = signed
    updated[EXE + ".sha256"] = f"{digest(signed)}  {EXE}\n".encode()
    updated["manifest.json"] = encode({name: digest(blob) for name, blob in updated.items()})
    package = zipped(updated)
    check_offline.verify_release(package)
    return package


def run(args):
    require(sys.platform == "win32", "Windows and the Windows SDK SignTool are required")
    require(args.signtool.is_absolute() and args.signtool.is_file() and
            args.signtool.name.lower() == "signtool.exe", "Specify the full Windows SDK signtool.exe path")
    require(re.fullmatch(r"[0-9a-fA-F]{40}", args.thumbprint), "Expected the certificate thumbprint")
    if args.verify_only:
        require(not args.machine_store and args.timestamp_url is None, "Verification needs no signing options")
    else:
        url = urlsplit(args.timestamp_url or "")
        require(url.scheme in {"https", "http"} and url.hostname and url.username is None,
                "Provide your certificate issuer's RFC 3161 timestamp URL")
        require(not args.output.exists(), "Choose a new output directory")
    contents = load_verified(args.package, args.sha256)
    with tempfile.TemporaryDirectory(prefix="curvealign-sign-") as tmp:
        path = Path(tmp) / EXE
        path.write_bytes(contents[EXE])
        if args.verify_only:
            verify_signature(path, args.signtool, args.thumbprint)
            return
        sign(path, args)
        signed = path.read_bytes()
        verify_signature(path, args.signtool, args.thumbprint)
        require(path.read_bytes() == signed, "Executable changed during verification")
        package = repack(contents, signed)
        # Read from the final ZIP and verify that exact executable a second time.
        final = unpack(package)
        require(final[EXE] == signed and final[SOURCE] == contents[SOURCE], "Final package mismatch")
        path.write_bytes(final[EXE])
        verify_signature(path, args.signtool, args.thumbprint)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=args.output.parent) as stage:
        result = Path(stage) / "release"
        result.mkdir()
        for name, data in ((WINDOWS, package), (SOURCE, contents[SOURCE])):
            (result / name).write_bytes(data)
            (result / (name + ".sha256")).write_bytes(f"{digest(data)}  {name}\n".encode())
        result.rename(args.output)
    print(digest(signed), EXE)
    print(digest(package), WINDOWS)
    print(digest(contents[SOURCE]), SOURCE)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--sha256", required=True, help="Independently reviewed ZIP SHA-256")
    parser.add_argument("--thumbprint", required=True, help="Expected certificate thumbprint in Windows")
    parser.add_argument("--signtool", required=True, type=Path, help="Full path to a trusted Windows SDK SignTool")
    parser.add_argument("--timestamp-url", help="RFC 3161 service for signing")
    parser.add_argument("--machine-store", action="store_true", help="Use LocalMachine instead of CurrentUser")
    parser.add_argument("--output", type=Path, default=ROOT / "dist/signed")
    parser.add_argument("--verify-only", action="store_true", help="Check a signed ZIP without using a private key")
    run(parser.parse_args())
