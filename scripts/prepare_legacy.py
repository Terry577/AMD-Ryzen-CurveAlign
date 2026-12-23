# SPDX-License-Identifier: GPL-3.0-only
"""Prepare an optional local compatibility folder from an existing licensed copy."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import tempfile

CONFIG = b'{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}\n'


def check_path(path):
    for current in (path, *path.parents):
        if current.is_symlink() or (current.exists() and
                getattr(current.lstat(), "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
            raise ValueError(f"Unexpected link or reparse point: {current}")


def prepare(source, application):
    if not (application / "AMD-Ryzen-CurveAlign.exe").is_file():
        raise FileNotFoundError("Point --application at the extracted AMD Ryzen CurveAlign installation")
    expected = json.loads((Path(__file__).resolve().parents[1] / "data/legacy-inputs.json").read_bytes())
    parent = application / "local-backends"
    check_path(parent)
    check_path(source)
    target = parent / "legacy-0.1.3"
    if target.exists() or target.is_symlink():
        raise FileExistsError(f"Existing folder will not be overwritten: {target}")
    parent.mkdir(exist_ok=True)
    stage = Path(tempfile.mkdtemp(prefix="prepare-", dir=parent))
    try:
        for name, digest in expected.items():
            if Path(name).name != name or name in (".", ".."):
                raise ValueError("Invalid input name")
            if name == "ryzen-smu-cli.runtimeconfig.json":
                data = CONFIG
            else:
                file = source / name
                check_path(file)
                if not file.is_file() or file.stat().st_size > 16 * 1024 * 1024:
                    raise ValueError(f"Missing or oversized input: {name}")
                data = file.read_bytes()
            if hashlib.sha256(data).hexdigest() != digest:
                raise ValueError(f"Unexpected Legacy 0.1.3 input: {name}")
            (stage / name).write_bytes(data)
        os.rename(stage, target)
    finally:
        if stage.exists():
            shutil.rmtree(stage)
    print(f"Prepared {len(expected)} files locally. Backend selection unchanged. {target}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--application", type=Path, required=True)
    args = parser.parse_args()
    prepare(args.source.absolute(), args.application.absolute())
