# SPDX-License-Identifier: GPL-3.0-only
"""Validate a private local ZIP and optionally stage its files in a new directory."""
import argparse
import hashlib
from pathlib import Path
import re
import shutil
import sqlite3
import tempfile
import zipfile

ROOT_FILES = {"history.sqlite3", "installation.key", "settings.json", "applied.cache", "boot.cache", "checkup.cache"}
LIMIT = 8 * 1024 ** 3


def validate_path(name):
    parts = name.split("/")
    if (name not in ROOT_FILES and (len(parts) < 2 or parts[0] not in ("reports", "logs"))) or any(
            part in {"", ".", ".."} or part.endswith((".", " ")) or
            re.search(r'[\\:*?"<>|\x00-\x1f]', part) or re.fullmatch(r"(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?", part)
            for part in parts):
        raise ValueError("Invalid backup entry")
    return parts


def stage(source, scratch):
    with zipfile.ZipFile(source) as archive:
        entries = archive.infolist()
        if len(entries) > 50000 or sum(i.file_size for i in entries) > LIMIT:
            raise ValueError("Backup exceeds staging limits")
        if archive.getinfo("SHA256SUMS").file_size > 16 * 1024 ** 2:
            raise ValueError("Manifest too large")
        hashes = {}
        for row in archive.read("SHA256SUMS").decode("utf-8").splitlines():
            digest, name = row.split("  ", 1)
            if not re.fullmatch("[0-9a-fA-F]{64}", digest) or name in hashes:
                raise ValueError("Invalid digest list")
            hashes[name] = digest.lower()
        if "history.sqlite3" not in hashes or sorted(archive.namelist()) != sorted([*hashes, "SHA256SUMS"]):
            raise ValueError("Manifest mismatch")
        seen = set()
        for name, expected in hashes.items():
            path = scratch.joinpath(*validate_path(name))
            key = name.casefold()
            if key in seen:
                raise ValueError("Conflicting file names")
            seen.add(key)
            path.parent.mkdir(parents=True, exist_ok=True)
            digest = hashlib.sha256()
            with archive.open(name) as src, path.open("xb") as dst:
                while block := src.read(1024 ** 2):
                    digest.update(block)
                    dst.write(block)
            if digest.hexdigest() != expected:
                raise ValueError(f"Digest mismatch for {name}")
    db = sqlite3.connect((scratch / "history.sqlite3").resolve().as_uri() + "?mode=ro&immutable=1", uri=True)
    try:
        db.execute("PRAGMA trusted_schema=OFF")
        db.execute("PRAGMA query_only=ON")
        version = db.execute("PRAGMA user_version").fetchone()[0]
        if version not in (1, 2):
            raise ValueError("Unsupported database version")
        tables = {"sessions", "steps", "profiles"} | ({"provenance", "reference_sets"} if version == 2 else set())
        found = set()
        for kind, name in db.execute("SELECT type,name FROM sqlite_master WHERE type!='index'"):
            if kind != "table" or name not in tables:
                raise ValueError("Unexpected database objects")
            found.add(name)
        if found != tables or db.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
            raise ValueError("History failed integrity checks")
        if db.execute("PRAGMA foreign_key_check").fetchone() or db.execute(
                "SELECT 1 FROM sessions WHERE status='running' OR revision!=1+(SELECT count(*) FROM steps WHERE session=sessions.id)").fetchone():
            raise ValueError("Inconsistent or interrupted run")
        counts = {t: db.execute("SELECT COUNT(*) FROM " + t).fetchone()[0] for t in sorted(tables)}
        print(f"Verified {len(hashes)} files, schema v{version}, {counts}")
    finally:
        db.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("backup", type=Path)
    parser.add_argument("--stage", type=Path, help="New private folder outside the application data directory")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=args.stage.parent if args.stage else None) as tmp:
        scratch = Path(tmp)
        stage(args.backup, scratch)
        if args.stage:
            args.stage.mkdir(mode=0o700, exist_ok=False)
            for path in scratch.iterdir():
                # Staging only. Never register tasks or replace the live data directory.
                shutil.move(str(path), str(args.stage / path.name))
            print("Staged to", args.stage)


if __name__ == "__main__":
    main()
