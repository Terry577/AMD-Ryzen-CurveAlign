from pathlib import Path

import pytest

from curvealign.infrastructure.persistence.settings_store import load_settings


def test_default_toml_loads() -> None:
    settings = load_settings(Path("config/default.toml"))
    assert settings.algorithm.minimum_offset == -50
    assert settings.algorithm.maximum_offset == 0
    assert settings.safety.restore_to_zero_on_exit


def test_v01_limits_cannot_be_overridden(tmp_path) -> None:
    settings_file = tmp_path / "unsafe.toml"
    settings_file.write_text(
        """
[algorithm]
minimum_offset = -60
maximum_offset = 0
offset_step = -1
""",
        encoding="utf-8",
    )
    with pytest.raises(ValueError, match="cannot be overridden"):
        load_settings(settings_file)
