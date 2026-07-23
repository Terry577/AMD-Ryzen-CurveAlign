"""TOML configuration loading."""

import tomllib
from pathlib import Path

from pydantic import ValidationError

from curvealign.config.schema import CurveAlignSettings


def load_settings(path: Path) -> CurveAlignSettings:
    """Read and validate one CurveAlign TOML settings file."""
    try:
        with path.open("rb") as handle:
            payload = tomllib.load(handle)
    except (OSError, tomllib.TOMLDecodeError) as exc:
        raise ValueError(f"could not load settings from {path}: {exc}") from exc
    try:
        return CurveAlignSettings.model_validate(payload)
    except ValidationError as exc:
        raise ValueError(f"invalid CurveAlign settings in {path}: {exc}") from exc
