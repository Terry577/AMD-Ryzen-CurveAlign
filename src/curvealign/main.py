"""CurveAlign v0.1 desktop entry point."""

import ctypes
import multiprocessing
import os
import subprocess
import sys
from pathlib import Path
from typing import Any

from curvealign.ui.main_window import create_application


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
                str(Path.cwd()),
                1,
            )
        )
    except OSError:
        result = 0
    if result <= 32:
        windll.user32.MessageBoxW(
            None,
            "CurveAlign 需要管理员权限才能访问内置硬件组件。",
            "CurveAlign",
            0x10,
        )
    return False


def main() -> int:
    """Launch the PySide6 desktop application."""
    multiprocessing.freeze_support()
    if not ensure_administrator():
        return 0
    app, window = create_application()
    window.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
