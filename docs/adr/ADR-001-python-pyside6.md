# ADR-001: Python and PySide6

Status: Accepted

CurveAlign uses Python 3.12 for the main application and PySide6 for the future Windows
desktop UI. The algorithm remains independent of Qt and runs outside the GUI thread.
