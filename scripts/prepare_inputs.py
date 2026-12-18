# SPDX-License-Identifier: GPL-3.0-only
"""Build-time acquisition of two immutable inputs. Never executed by CurveAlign."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import tempfile
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SPEC = json.loads((ROOT / "scripts/inputs.json").read_bytes())
CACHE = ROOT / ".inputs"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def verify(data, sha, name):
    if digest(data) != sha:
        raise ValueError(f"SHA-256 mismatch for {name}")
    return data


def store(file, data):
    with tempfile.NamedTemporaryFile(dir=CACHE, delete=False) as stream:
        stream.write(data)
    try:
        os.replace(stream.name, file)
    finally:
        Path(stream.name).unlink(missing_ok=True)


def acquire(name, url, sha, allow_download):
    file = CACHE / name
    if file.is_symlink():
        raise ValueError(f"Unexpected symbolic link: {name}")
    if not file.exists():
        if not allow_download:
            raise FileNotFoundError(f"Missing {name}. Use scripts/prepare_inputs.py --fetch first.")
        if not url.startswith("https://"):
            raise ValueError("HTTPS is required")
        print(f"Fetching pinned build input {name}", flush=True)
        with urllib.request.urlopen(url, timeout=60) as response:
            if not response.url.startswith("https://"):
                raise ValueError("Unexpected redirect")
            data = response.read(2 * 1024 * 1024)
        store(file, verify(data, sha, name))
    verify(file.read_bytes(), sha, name)
    return file


def prepare(allow_download=False):
    CACHE.mkdir(exist_ok=True)
    for name, entry in SPEC["inputs"].items():
        acquire(name, entry["url"], entry["sha256"], allow_download)
    group = SPEC["modules"]["third_party/ryzen-smu-cli/ZenStates-Core.dll"]
    archive = acquire("PawnIO.Modules-0.2.4.zip", group["release"], group["archive_sha256"], allow_download)
    with zipfile.ZipFile(archive) as source:
        for resource, sha in group["modules"].items():
            name = resource.rsplit(".", 2)[1] + ".bin"
            data = verify(source.read(name), sha, name)
            output = CACHE / name
            if output.is_symlink():
                raise ValueError(f"Unexpected symbolic link: {name}")
            if not output.exists():
                store(output, data)
            verify(output.read_bytes(), sha, name)
    print("Verified x64 InpOut and three signed-module release hashes.")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--fetch", action="store_true", help="Download missing build inputs")
    prepare(cli.parse_args().fetch)
