# SPDX-License-Identifier: GPL-3.0-only
"""Exercise the WPF fixture suite on an interactive Windows desktop without hardware access."""
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src/CurveAlign.App/bin/Release/net10.0-windows/win-x64/CurveAlign.dll"
EXPECTED = set("""
    main main-compact main-detailed-min main-detailed main-live main-completed
    settings-general settings-about settings-changelog settings-history settings-backup
    license notices source confirmation hardware-info result-application tuning-checkup
    tuning-checkup-narrow device-tuning-curves silicon-quality-curves error information
    completion phrase sampling co-floor
""".split())


def check(directory, culture):
    output = directory / culture
    run = subprocess.run(["dotnet", str(APP), "--screenshot-suite", str(output), culture],
                         cwd=ROOT, timeout=120)
    error = directory / (culture + ".error.txt")
    if error.is_file():
        raise RuntimeError(error.read_text(encoding="utf-8-sig"))
    run.check_returncode()
    images = {path.stem: path.read_bytes() for path in output.glob("*.png")}
    if images.keys() != EXPECTED:
        raise ValueError(f"{culture}: unexpected or missing fixtures {images.keys() ^ EXPECTED}")
    for name, data in images.items():
        if not data.startswith(b"\x89PNG\r\n\x1a\n") or not data.endswith(b"IEND\xaeB`\x82"):
            raise ValueError(f"{culture}: incomplete screenshot {name}")
    if len({images[key] for key in ("license", "notices", "source")}) != 3:
        raise ValueError(f"{culture}: license tabs did not render separately")
    print(f"{culture}: {len(images)} WPF fixtures")
    return images["main-compact"]


if __name__ == "__main__":
    if sys.platform != "win32" or not APP.is_file():
        sys.exit("Build the Release solution on Windows first.")
    with tempfile.TemporaryDirectory() as scratch:
        if check(Path(scratch), "zh-CN") == check(Path(scratch), "en-US"):
            raise ValueError("No language change on the compact view")
