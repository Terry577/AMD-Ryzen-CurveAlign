"""CurveAlign desktop entry point."""

import ctypes
import multiprocessing
import os
import subprocess
import sys
from typing import Any

from curvealign.ui.i18n import UiStrings
from curvealign.ui.main_window import (
    create_application,
    resolve_startup_ui_language,
)


def configure_windows_app_identity() -> None:
    """Give the elevated process a stable taskbar identity and icon grouping."""
    if os.name != "nt":
        return
    windll: Any = vars(ctypes)["windll"]
    try:
        windll.shell32.SetCurrentProcessExplicitAppUserModelID("CurveAlign.ARCA.0.2")
    except OSError:
        pass


def ensure_administrator() -> bool:
    """Relaunch the Windows process through UAC when it is not already elevated."""
    if os.name != "nt":
        return True
    windll: Any = vars(ctypes)["windll"]
    try:
        if bool(windll.shell32.IsUserAnAdmin()):
            return True
    except OSError:
        pass

    if getattr(sys, "frozen", False):
        executable = sys.executable
        arguments = subprocess.list2cmdline(sys.argv[1:])
    else:
        executable = sys.executable
        arguments = subprocess.list2cmdline(["-m", "curvealign.main", *sys.argv[1:]])
    try:
        result = int(
            windll.shell32.ShellExecuteW(
                None,
                "runas",
                executable,
                arguments,
                os.getcwd(),
                1,
            )
        )
    except OSError:
        result = 0
    if result <= 32:
        windll.user32.MessageBoxW(
            None,
            UiStrings(resolve_startup_ui_language()).text("administrator_required"),
            "CurveAlign",
            0x10,
        )
    return False


def main() -> int:
    """Launch the PySide6 desktop application."""
    multiprocessing.freeze_support()
    if not ensure_administrator():
        return 0
    configure_windows_app_identity()
    app, window = create_application()
    window.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
