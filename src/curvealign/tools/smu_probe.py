"""Run the strictly read-only ryzen-smu-cli development probe."""

import argparse
import json
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from curvealign.domain.errors import BackendError
from curvealign.infrastructure.smu.ryzen_smu_cli import RyzenSmuCliReader


def _command_payload(stdout: str, stderr: str) -> dict[str, str]:
    return {"stdout": stdout, "stderr": stderr}


def collect_probe(executable: Path) -> dict[str, Any]:
    """Collect all authorized read-only CLI responses and parsed values."""
    reader = RyzenSmuCliReader(executable)
    version = reader.version()
    offsets, offset_result = reader.offsets()
    enabled, enabled_result = reader.enabled_cores()
    physical, physical_result = reader.physical_cores()
    fmax_mhz, fmax_result = reader.fmax()
    return {
        "schema_version": 1,
        "probe": "smu-read-only",
        "captured_at_utc": datetime.now(UTC).isoformat(),
        "executable_name": reader.executable_path.name,
        "write_attempted": False,
        "version": _command_payload(version.stdout, version.stderr),
        "offsets": {
            "cli_logical_order": offsets,
            **_command_payload(offset_result.stdout, offset_result.stderr),
        },
        "enabled_cores": {
            "statuses": {str(key): value for key, value in enabled.items()},
            **_command_payload(enabled_result.stdout, enabled_result.stderr),
        },
        "physical_cores": {
            "statuses": {str(key): value for key, value in physical.items()},
            **_command_payload(physical_result.stdout, physical_result.stderr),
        },
        "fmax": {
            "megahertz": fmax_mhz,
            **_command_payload(fmax_result.stdout, fmax_result.stderr),
        },
        "mapping_warning": (
            "Arca ryzen-smu-cli exposes enabled-core to physical-slot mapping, but it "
            "does not expose the complete Windows physical-core/SMT-thread mapping; "
            "do not infer Windows logical processor IDs from line order alone."
        ),
    }


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--exe",
        type=Path,
        default=Path("third_party/ryzen-smu-cli/ryzen-smu-cli.exe"),
    )
    parser.add_argument("--output", type=Path, default=Path("reports/smu-readonly.json"))
    args = parser.parse_args()
    try:
        report = collect_probe(args.exe)
    except BackendError as exc:
        parser.exit(2, f"SMU probe failed: {exc}\n")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(
        json.dumps(report, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )
    print(f"Read-only probe complete: {args.output.resolve()}")
    print("No Curve Optimizer write command was issued.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
