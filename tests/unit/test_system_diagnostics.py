import ctypes
from unittest.mock import patch

from curvealign.diagnostics import system


def test_non_windows_snapshot_is_explicitly_unsupported() -> None:
    with patch.object(system.os, "name", "posix"):
        snapshot = system.collect_system_snapshot()
    assert not snapshot.is_windows
    assert not snapshot.windows_supported
    assert not snapshot.is_administrator
    assert isinstance(snapshot.to_dict(), dict)


def test_mock_windows_snapshot_reads_registry_and_admin() -> None:
    class Key:
        def __enter__(self):
            return self

        def __exit__(self, *_args):
            return False

    class Registry:
        HKEY_LOCAL_MACHINE = 1

        @staticmethod
        def OpenKey(*_args):
            return Key()

        @staticmethod
        def QueryValueEx(_key, name):
            return (
                "AuthenticAMD" if name == "VendorIdentifier" else "AMD Ryzen 7 9800X3D",
                None,
            )

    class Shell:
        @staticmethod
        def IsUserAnAdmin():
            return 1

    class Windll:
        shell32 = Shell()

    with (
        patch.object(system.os, "name", "nt"),
        patch.object(system.importlib, "import_module", return_value=Registry()),
        patch.dict(vars(ctypes), {"windll": Windll()}),
        patch.object(system.platform, "release", return_value="11"),
        patch.object(system.platform, "system", return_value="Windows"),
    ):
        snapshot = system.collect_system_snapshot()
    assert snapshot.windows_supported
    assert snapshot.is_administrator
    assert snapshot.is_amd
    assert snapshot.cpu_model.endswith("9800X3D")


def test_windows_arm64_is_not_treated_as_supported_hardware_mode() -> None:
    with (
        patch.object(system.os, "name", "nt"),
        patch.object(system.importlib, "import_module", side_effect=ImportError),
        patch.dict(
            system.os.environ,
            {
                "PROCESSOR_ARCHITEW6432": "ARM64",
                "PROCESSOR_ARCHITECTURE": "AMD64",
            },
            clear=True,
        ),
        patch.object(system.platform, "release", return_value="11"),
        patch.object(system.platform, "machine", return_value="AMD64"),
        patch.object(system.platform, "system", return_value="Windows"),
    ):
        snapshot = system.collect_system_snapshot()
    assert snapshot.is_windows
    assert not snapshot.windows_supported
    assert snapshot.architecture == "ARM64"
