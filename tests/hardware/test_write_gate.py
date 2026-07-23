import os

import pytest


@pytest.mark.hardware
def test_real_write_tests_require_explicit_environment_gate() -> None:
    if os.environ.get("CURVEALIGN_ALLOW_HARDWARE_WRITE") != "1":
        pytest.skip("CURVEALIGN_ALLOW_HARDWARE_WRITE=1 is required")
    pytest.skip("No real hardware write test is implemented in development round one")
