# SPDX-License-Identifier: GPL-3.0-only
"""Regenerate the release source list from reviewed Git paths, never from the whole filesystem."""
import subprocess

from distribution import ROOT, source_inventory

if __name__ == "__main__":
    paths = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode("utf-8")
    entries = sorted(set(paths.rstrip("\0").split("\0")))
    target = ROOT / "scripts/source-files.txt"
    previous = target.read_bytes()
    try:
        target.write_bytes("".join(name + "\n" for name in entries).encode("utf-8"))
        print(f"Validated {len(source_inventory())} source files. Review and stage scripts/source-files.txt.")
    except Exception:
        target.write_bytes(previous)
        raise
