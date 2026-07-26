"""Shared subprocess configuration for the Windows desktop application."""

from __future__ import annotations

import subprocess
import sys
from typing import Any


def hidden_window_subprocess_kwargs() -> dict[str, Any]:
    """Return flags that keep console helpers invisible while preserving pipes."""
    kwargs: dict[str, Any] = {
        "creationflags": int(getattr(subprocess, "CREATE_NO_WINDOW", 0)),
    }
    if sys.platform != "win32":
        return kwargs

    startup_info_factory = getattr(subprocess, "STARTUPINFO", None)
    if startup_info_factory is not None:
        startup_info = startup_info_factory()
        startup_info.dwFlags |= int(getattr(subprocess, "STARTF_USESHOWWINDOW", 1))
        startup_info.wShowWindow = int(getattr(subprocess, "SW_HIDE", 0))
        kwargs["startupinfo"] = startup_info
    return kwargs
