from curvealign.diagnostics.models import DiagnosticStatus, PhaseConclusion
from curvealign.diagnostics.reporting import (
    CHECK_ORDER,
    phase_conclusion,
    render_diagnostics_summary,
)


def test_phase_zero_pass_requires_every_critical_pass() -> None:
    passed = dict.fromkeys(CHECK_ORDER, DiagnosticStatus.PASS)
    assert phase_conclusion(passed) is PhaseConclusion.PASS
    passed["SMU/Windows cross-mapping"] = DiagnosticStatus.UNVERIFIED
    assert phase_conclusion(passed) is PhaseConclusion.PASS
    passed["Underlying refresh speed"] = DiagnosticStatus.UNVERIFIED
    assert phase_conclusion(passed) is PhaseConclusion.INCOMPLETE
    passed["Underlying refresh speed"] = DiagnosticStatus.FAIL
    assert phase_conclusion(passed) is PhaseConclusion.FAIL
    assert phase_conclusion({}) is PhaseConclusion.INCOMPLETE


def test_markdown_lists_four_state_checks_and_conclusion() -> None:
    checks = dict.fromkeys(CHECK_ORDER, DiagnosticStatus.PASS)
    checks["HWiNFO trend agreement"] = DiagnosticStatus.NOT_TESTED
    text = render_diagnostics_summary(checks, {"CPU model": "AMD | test"})
    assert "PHASE_0_INCOMPLETE" in text
    assert "NOT TESTED" in text
    assert "AMD \\| test" in text
