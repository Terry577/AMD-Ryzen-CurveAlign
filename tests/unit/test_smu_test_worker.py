from pathlib import Path
from unittest.mock import MagicMock, patch

from curvealign.application.worker import SmuTestWorker


def test_legacy_smu_test_worker_never_calls_fmax() -> None:
    reader = MagicMock()
    reader.version.return_value.stdout = "0.1.3\n"
    reader.offsets.return_value = ([0, 0], MagicMock())
    payloads: list[object] = []
    worker = SmuTestWorker(
        Path("ryzen-smu-cli.exe"),
        supports_fmax=False,
        backend_id="legacy",
        backend_version="0.1.3",
    )
    worker.completed.connect(payloads.append)

    with patch(
        "curvealign.application.worker.RyzenSmuCliReader",
        return_value=reader,
    ) as reader_type:
        worker.run()

    reader_type.assert_called_once_with(
        Path("ryzen-smu-cli.exe"),
        legacy_output=True,
    )
    reader.fmax.assert_not_called()
    assert payloads == [
        {
            "version": "0.1.3",
            "offsets": [0, 0],
            "fmax_mhz": None,
            "fmax_error": None,
            "fmax_supported": False,
            "backend_id": "legacy",
            "backend_version": "0.1.3",
        }
    ]
