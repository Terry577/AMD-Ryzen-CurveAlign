"""CurveAlign v0.1 desktop entry point."""

import multiprocessing

from curvealign.ui.main_window import create_application


def main() -> int:
    """Launch the PySide6 desktop application."""
    multiprocessing.freeze_support()
    app, window = create_application()
    window.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
