import csv
import json

from curvealign.tools.mock_run import EXPECTED_OFFSETS, run_mock


def test_required_eight_core_mock_flow_and_reports(tmp_path) -> None:
    assert run_mock(tmp_path) == EXPECTED_OFFSETS

    report = json.loads((tmp_path / "result.json").read_text(encoding="utf-8"))
    calculated = {item["physical_core_id"]: item["offset"] for item in report["results"]}
    assert calculated == EXPECTED_OFFSETS
    assert report["configuration"]["boost_override_mhz"] == 0
    assert report["configuration"]["minimum_offset"] == -30
    assert report["session"]["status"] == "completed"
    assert report["session"]["original_fmax_mhz"] is None
    assert report["session"]["test_fmax_mhz"] is None
    assert report["session"]["restored_original_fmax"] is True
    assert report["voltage_profiles"] == []
    assert all(item["measurements"] for item in report["results"])
    assert all(
        "trimmed_mean_v" in measurement["statistics"]
        for item in report["results"]
        for measurement in item["measurements"]
    )

    with (tmp_path / "results.csv").open(newline="", encoding="utf-8") as handle:
        rows = list(csv.DictReader(handle))
    assert len(rows) == 8
    assert {int(row["physical_core_id"]): int(row["calculated_offset"]) for row in rows} == (
        EXPECTED_OFFSETS
    )
    assert report["session"]["restored_all_cores_to_zero"] is True
    with (tmp_path / "candidates.csv").open(newline="", encoding="utf-8") as handle:
        candidates = list(csv.DictReader(handle))
    assert candidates
    assert "trimmed_mean_voltage_v" in candidates[0]
    assert (tmp_path / "samples.csv").stat().st_size > 0
    with (tmp_path / "voltage_profiles.csv").open(
        newline="",
        encoding="utf-8",
    ) as handle:
        profiles = list(csv.DictReader(handle))
    assert profiles == []
