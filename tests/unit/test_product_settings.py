import json

import pytest

from curvealign.config.product import ProductSettings
from curvealign.infrastructure.persistence.settings_store import (
    load_product_settings,
    save_product_settings,
)


def test_product_settings_round_trip_without_confirmation_phrase(tmp_path) -> None:
    path = tmp_path / "settings.json"
    settings = ProductSettings(
        selected_sensor_id="/lpc/voltage/4",
        selected_hardware_id="/lpc/nct",
        selected_sensor_name="Vcore",
        core_ranking=[3, 1, 2, 4, 5, 0, 7, 6],
        minimum_co_offset=-20,
        use_internal_workload=False,
        use_measured_ranking=True,
        enable_voltage_limit_test=True,
        hardware_mode_enabled=True,
    )
    save_product_settings(path, settings)
    loaded = load_product_settings(path)
    assert loaded == settings
    payload = json.loads(path.read_text(encoding="utf-8"))
    assert "I UNDERSTAND" not in json.dumps(payload)
    assert payload["use_internal_workload"] is False
    assert payload["use_measured_ranking"] is True
    assert payload["enable_voltage_limit_test"] is True
    assert "smu_cli_path" not in payload
    assert "sensor_helper_path" not in payload
    assert load_product_settings(tmp_path / "missing.json") == ProductSettings()


def test_product_settings_ignore_legacy_component_paths() -> None:
    settings = ProductSettings.model_validate(
        {
            "smu_cli_path": "C:/old/custom/ryzen-smu-cli.exe",
            "sensor_helper_path": "C:/old/custom/CurveAlign.SensorHelper.exe",
        }
    )
    payload = settings.model_dump()
    assert "smu_cli_path" not in payload
    assert "sensor_helper_path" not in payload


def test_product_settings_reject_invalid_ranking() -> None:
    with pytest.raises(ValueError):
        ProductSettings(core_ranking=[0, 1, 1])
    with pytest.raises(ValueError):
        ProductSettings(minimum_co_offset=0)
    with pytest.raises(ValueError):
        ProductSettings(minimum_co_offset=-51)
