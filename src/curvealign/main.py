"""CurveAlign development-round entry point."""

from curvealign import __version__


def main() -> int:
    """Print the current project status without starting an incomplete GUI."""
    print(f"CurveAlign {__version__}")
    print("Phase 0 scaffold: use curvealign.tools.mock_run or curvealign.tools.smu_probe.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
