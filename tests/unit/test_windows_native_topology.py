import ctypes
import struct
from unittest.mock import patch

import pytest

from curvealign.infrastructure.topology import windows_native


def core_record(
    mask: int,
    *,
    group: int = 0,
    efficiency: int = 0,
    flags: int = 1,
) -> bytes:
    record = bytearray(48)
    struct.pack_into("<II", record, 0, 0, 48)
    record[8] = flags
    record[9] = efficiency
    struct.pack_into("<H", record, 30, 1)
    struct.pack_into("<Q", record, 32, mask)
    struct.pack_into("<H", record, 40, group)
    return bytes(record)


def numa_record(node: int) -> bytes:
    record = bytearray(12)
    struct.pack_into("<III", record, 0, 1, 12, node)
    return bytes(record)


def cpu_set_record(
    processor: int,
    *,
    core: int,
    efficiency: int,
    scheduling: int,
) -> bytes:
    record = bytearray(32)
    struct.pack_into("<II", record, 0, 32, 0)
    struct.pack_into("<H", record, 12, 0)
    record[14] = processor
    record[15] = core
    record[18] = efficiency
    record[20] = scheduling
    return bytes(record)


def test_parse_smt_and_windows_processor_groups() -> None:
    blob = core_record((1 << 0) | (1 << 8), efficiency=10) + core_record(
        (1 << 1) | (1 << 9),
        efficiency=5,
    )
    cores = windows_native.parse_processor_core_relationships(blob, (16,))
    assert [item.global_id for item in cores[0].logical_processors] == [0, 8]
    assert cores[0].efficiency_class == 10
    assert cores[0].smt_flag

    grouped = windows_native.parse_processor_core_relationships(
        core_record((1 << 2), group=1),
        (64, 4),
    )
    assert grouped[0].logical_processors[0].global_id == 66
    assert grouped[0].logical_processors[0].group == 1
    assert grouped[0].logical_processors[0].processor_number == 2


def test_parse_numa_and_reject_malformed_buffers() -> None:
    assert windows_native.parse_numa_nodes(numa_record(1) + numa_record(0)) == (0, 1)
    with pytest.raises(ValueError, match="truncated"):
        windows_native.parse_processor_core_relationships(b"\0", (1,))
    with pytest.raises(ValueError, match="pointer"):
        windows_native.parse_processor_core_relationships(core_record(1), (1,), pointer_size=2)
    with pytest.raises(ValueError, match="unknown group"):
        windows_native.parse_processor_core_relationships(core_record(1, group=2), (1,))
    with pytest.raises(ValueError, match="no processor"):
        windows_native.parse_processor_core_relationships(numa_record(0), (1,))
    with pytest.raises(ValueError, match="truncated NUMA"):
        windows_native.parse_numa_nodes(struct.pack("<II", 1, 8))


def test_parse_cpu_set_efficiency_and_scheduling_class() -> None:
    blob = cpu_set_record(0, core=0, efficiency=3, scheduling=7) + cpu_set_record(
        1,
        core=1,
        efficiency=2,
        scheduling=5,
    )
    parsed = windows_native.parse_cpu_set_information(blob)
    assert parsed[(0, 0)] == (0, 3, 7)
    assert parsed[(0, 1)] == (1, 2, 5)
    with pytest.raises(ValueError, match="invalid CPU Set"):
        windows_native.parse_cpu_set_information(struct.pack("<II", 7, 0))
    with pytest.raises(ValueError, match="duplicate"):
        windows_native.parse_cpu_set_information(
            cpu_set_record(0, core=0, efficiency=0, scheduling=0) * 2
        )


def test_real_collection_rejects_non_windows() -> None:
    with (
        patch.object(windows_native.os, "name", "posix"),
        pytest.raises(OSError, match="only available on Windows"),
    ):
        windows_native.collect_windows_topology()


def test_collect_windows_topology_with_mock_kernel() -> None:
    class Function:
        def __init__(self, value=0):
            self.value = value
            self.argtypes = None
            self.restype = None

        def __call__(self, *args):
            if args and self.value == "affinity":
                pointer = ctypes.cast(
                    args[1],
                    ctypes.POINTER(windows_native._GroupAffinity),
                )
                pointer.contents.Group = 0
                pointer.contents.Mask = 3
                return 1
            return self.value

    class Kernel:
        GetActiveProcessorGroupCount = Function(1)
        GetActiveProcessorCount = Function(4)
        GetCurrentThread = Function(123)
        GetThreadGroupAffinity = Function("affinity")

    blobs = {
        0: core_record(0b0101, efficiency=1) + core_record(0b1010, efficiency=0),
        1: numa_record(0),
    }
    with (
        patch.object(windows_native.os, "name", "nt"),
        patch.dict(vars(ctypes), {"WinDLL": lambda *_args, **_kwargs: Kernel()}),
        patch.object(
            windows_native,
            "_read_relationship_buffer",
            side_effect=lambda _kernel, relation: blobs[relation],
        ),
        patch.object(
            windows_native,
            "_read_cpu_set_buffer",
            return_value=b"".join(
                cpu_set_record(
                    processor,
                    core=processor % 2,
                    efficiency=1 if processor in {0, 2} else 0,
                    scheduling=8 if processor in {0, 2} else 4,
                )
                for processor in range(4)
            ),
        ),
        patch.object(
            windows_native.psutil.Process,
            "cpu_affinity",
            return_value=[0, 1, 2, 3],
        ),
    ):
        snapshot = windows_native.collect_windows_topology()
    assert snapshot.processor_group_count == 1
    assert snapshot.logical_processor_count == 4
    assert snapshot.numa_nodes == (0,)
    assert snapshot.current_thread_affinity_mask == 3
    assert snapshot.cppc_status == "PARTIAL"
    assert snapshot.physical_cores[0].scheduling_class == 8
