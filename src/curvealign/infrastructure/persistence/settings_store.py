"""JSON product-settings persistence plus TOML diagnostic configuration loading."""

import json
import tomllib
from pathlib import Path

from pydantic import ValidationError

from curvealign.config.product import ProductSettings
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


def load_product_settings(path: Path) -> ProductSettings:
    """Load UI settings, returning defaults when the file does not exist."""
    if not path.exists():
        return ProductSettings()
    try:
        payload = json.loads(path.read_text(encoding="utf-8"))
        return ProductSettings.model_validate(payload)
    except (OSError, json.JSONDecodeError, ValidationError) as exc:
        raise ValueError(f"invalid CurveAlign product settings in {path}: {exc}") from exc


def save_product_settings(path: Path, settings: ProductSettings) -> None:
    """Persist settings atomically without any hardware confirmation phrase."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(".tmp")
    temporary.write_text(
        json.dumps(settings.model_dump(mode="json"), indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
        newline="\n",
    )
    temporary.replace(path)
