"""Windows native processor topology collection through ctypes."""

from __future__ import annotations

import ctypes
import os
import struct
from ctypes import wintypes
from dataclasses import replace
from typing import Any

import psutil

from curvealign.diagnostics.models import (
    LogicalProcessorLocation,
    PhysicalCoreInfo,
    WindowsTopologySnapshot,
)

RELATION_PROCESSOR_CORE = 0
RELATION_NUMA_NODE = 1
ERROR_INSUFFICIENT_BUFFER = 122


class _GroupAffinity(ctypes.Structure):
    _fields_ = [
        ("Mask", ctypes.c_size_t),
        ("Group", wintypes.WORD),
        ("Reserved", wintypes.WORD * 3),
    ]


def _iter_relationship_records(blob: bytes) -> list[tuple[int, bytes]]:
    records: list[tuple[int, bytes]] = []
    position = 0
    while position < len(blob):
        if len(blob) - position < 8:
            raise ValueError("truncated topology relationship header")
        relationship, size = struct.unpack_from("<II", blob, position)
        if size < 8 or position + size > len(blob):
            raise ValueError("invalid topology relationship size")
        records.append((relationship, blob[position : position + size]))
        position += size
    return records


def parse_processor_core_relationships(
    blob: bytes,
    active_processors_per_group: tuple[int, ...],
    *,
    pointer_size: int = ctypes.sizeof(ctypes.c_size_t),
) -> tuple[PhysicalCoreInfo, ...]:
    """Parse `RelationProcessorCore` records from a Windows API buffer."""
    if pointer_size not in {4, 8}:
        raise ValueError("pointer size must be 4 or 8")
    group_offsets: list[int] = []
    total = 0
    for count in active_processors_per_group:
        group_offsets.append(total)
        total += count

    cores: list[PhysicalCoreInfo] = []
    group_affinity_offset = 32
    group_affinity_size = pointer_size + 8
    mask_format = "<Q" if pointer_size == 8 else "<I"
    for relationship, record in _iter_relationship_records(blob):
        if relationship != RELATION_PROCESSOR_CORE:
            continue
        if len(record) < group_affinity_offset:
            raise ValueError("truncated processor relationship")
        flags = record[8]
        efficiency_class = record[9]
        group_count = struct.unpack_from("<H", record, 30)[0]
        required_size = group_affinity_offset + group_count * group_affinity_size
        if len(record) < required_size or group_count == 0:
            raise ValueError("truncated processor group affinity")
        logical: list[LogicalProcessorLocation] = []
        for index in range(group_count):
            offset = group_affinity_offset + index * group_affinity_size
            mask = struct.unpack_from(mask_format, record, offset)[0]
            group = struct.unpack_from("<H", record, offset + pointer_size)[0]
            if group >= len(active_processors_per_group):
                raise ValueError(f"processor relationship references unknown group {group}")
            for processor_number in range(active_processors_per_group[group]):
                if mask & (1 << processor_number):
                    logical.append(
                        LogicalProcessorLocation(
                            global_id=group_offsets[group] + processor_number,
                            group=group,
                            processor_number=processor_number,
                        )
                    )
        if not logical:
            raise ValueError("physical core has no active logical processors")
        cores.append(
            PhysicalCoreInfo(
                physical_core_id=len(cores),
                logical_processors=tuple(logical),
                efficiency_class=efficiency_class,
                scheduling_class=None,
                smt_flag=bool(flags & 1),
            )
        )
    if not cores:
        raise ValueError("no processor-core relationships found")
    return tuple(cores)


def parse_numa_nodes(blob: bytes) -> tuple[int, ...]:
    """Parse unique NUMA node identifiers from relationship records."""
    nodes: set[int] = set()
    for relationship, record in _iter_relationship_records(blob):
        if relationship == RELATION_NUMA_NODE:
            if len(record) < 12:
                raise ValueError("truncated NUMA relationship")
            nodes.add(struct.unpack_from("<I", record, 8)[0])
    return tuple(sorted(nodes))


def parse_cpu_set_information(
    blob: bytes,
) -> dict[tuple[int, int], tuple[int, int, int]]:
    """Parse group/logical index to core, Efficiency Class, and Scheduling Class."""
    result: dict[tuple[int, int], tuple[int, int, int]] = {}
    position = 0
    while position < len(blob):
        if len(blob) - position < 8:
            raise ValueError("truncated CPU Set header")
        size, information_type = struct.unpack_from("<II", blob, position)
        if size < 8 or position + size > len(blob):
            raise ValueError("invalid CPU Set record size")
        if information_type == 0:
            if size < 32:
                raise ValueError("truncated CPU Set information")
            group = struct.unpack_from("<H", blob, position + 12)[0]
            logical_index = blob[position + 14]
            core_index = blob[position + 15]
            efficiency_class = blob[position + 18]
            scheduling_class = blob[position + 20]
            key = (group, logical_index)
            if key in result:
                raise ValueError(f"duplicate CPU Set location {key}")
            result[key] = (core_index, efficiency_class, scheduling_class)
        position += size
    return result


def _read_relationship_buffer(kernel32: Any, relationship: int) -> bytes:
    function = kernel32.GetLogicalProcessorInformationEx
    function.argtypes = [
        wintypes.DWORD,
        ctypes.c_void_p,
        ctypes.POINTER(wintypes.DWORD),
    ]
    function.restype = wintypes.BOOL
    length = wintypes.DWORD(0)
    function(relationship, None, ctypes.byref(length))
    error = int(getattr(ctypes, "get_last_error", lambda: 0)())
    if error != ERROR_INSUFFICIENT_BUFFER or length.value == 0:
        raise OSError(error, "GetLogicalProcessorInformationEx sizing failed")
    buffer = ctypes.create_string_buffer(length.value)
    if not function(relationship, buffer, ctypes.byref(length)):
        error = int(getattr(ctypes, "get_last_error", lambda: 0)())
        raise OSError(error, "GetLogicalProcessorInformationEx failed")
    return bytes(buffer.raw[: length.value])


def _read_cpu_set_buffer(kernel32: Any) -> bytes:
    function = kernel32.GetSystemCpuSetInformation
    function.argtypes = [
        ctypes.c_void_p,
        wintypes.ULONG,
        ctypes.POINTER(wintypes.ULONG),
        wintypes.HANDLE,
        wintypes.ULONG,
    ]
    function.restype = wintypes.BOOL
    length = wintypes.ULONG(0)
    function(None, 0, ctypes.byref(length), None, 0)
    if length.value == 0:
        return b""
    buffer = ctypes.create_string_buffer(length.value)
    if not function(buffer, length.value, ctypes.byref(length), None, 0):
        error = int(getattr(ctypes, "get_last_error", lambda: 0)())
        raise OSError(error, "GetSystemCpuSetInformation failed")
    return bytes(buffer.raw[: length.value])


def collect_windows_topology() -> WindowsTopologySnapshot:
    """Collect processor groups, NUMA nodes, native core masks, and current affinity."""
    if os.name != "nt":
        raise OSError("Windows native topology APIs are only available on Windows")
    win_dll: Any = vars(ctypes)["WinDLL"]
    kernel32 = win_dll("kernel32", use_last_error=True)
    kernel32.GetActiveProcessorGroupCount.restype = wintypes.WORD
    kernel32.GetActiveProcessorCount.argtypes = [wintypes.WORD]
    kernel32.GetActiveProcessorCount.restype = wintypes.DWORD
    group_count = int(kernel32.GetActiveProcessorGroupCount())
    if group_count <= 0:
        raise OSError("Windows reported no active processor groups")
    active_counts = tuple(
        int(kernel32.GetActiveProcessorCount(group)) for group in range(group_count)
    )
    core_blob = _read_relationship_buffer(kernel32, RELATION_PROCESSOR_CORE)
    numa_blob = _read_relationship_buffer(kernel32, RELATION_NUMA_NODE)
    cores = parse_processor_core_relationships(core_blob, active_counts)
    numa_nodes = parse_numa_nodes(numa_blob)
    cpu_set_evidence: tuple[str, ...] = ()
    try:
        cpu_sets = parse_cpu_set_information(_read_cpu_set_buffer(kernel32))
        updated_cores: list[PhysicalCoreInfo] = []
        for core in cores:
            entries = [
                cpu_sets[(logical.group, logical.processor_number)]
                for logical in core.logical_processors
                if (logical.group, logical.processor_number) in cpu_sets
            ]
            efficiencies = {entry[1] for entry in entries}
            scheduling = {entry[2] for entry in entries}
            updated_cores.append(
                replace(
                    core,
                    efficiency_class=(
                        next(iter(efficiencies))
                        if len(efficiencies) == 1
                        else core.efficiency_class
                    ),
                    scheduling_class=(next(iter(scheduling)) if len(scheduling) == 1 else None),
                )
            )
        cores = tuple(updated_cores)
        cpu_set_evidence = tuple(
            f"CPU Set group {group} processor {processor}: "
            f"CoreIndex={values[0]}, EfficiencyClass={values[1]}, "
            f"SchedulingClass={values[2]}"
            for (group, processor), values in sorted(cpu_sets.items())
        )
    except (AttributeError, OSError, ValueError):
        cpu_set_evidence = ("GetSystemCpuSetInformation unavailable or unparseable",)

    affinity = _GroupAffinity()
    kernel32.GetCurrentThread.restype = wintypes.HANDLE
    kernel32.GetThreadGroupAffinity.argtypes = [
        wintypes.HANDLE,
        ctypes.POINTER(_GroupAffinity),
    ]
    kernel32.GetThreadGroupAffinity.restype = wintypes.BOOL
    has_thread_affinity = bool(
        kernel32.GetThreadGroupAffinity(kernel32.GetCurrentThread(), ctypes.byref(affinity))
    )
    try:
        available = tuple(sorted(psutil.Process().cpu_affinity()))
    except (AttributeError, psutil.Error):
        available = ()
    efficiency_values = sorted(
        {core.efficiency_class for core in cores if core.efficiency_class is not None},
        reverse=True,
    )
    scheduling_values = {
        core.scheduling_class for core in cores if core.scheduling_class is not None
    }
    evidence = (
        tuple(f"EfficiencyClass={value}" for value in efficiency_values)
        + tuple(f"SchedulingClass={value}" for value in sorted(scheduling_values, reverse=True))
        + cpu_set_evidence
    )
    cppc_status = (
        "PARTIAL" if len(efficiency_values) > 1 or len(scheduling_values) > 1 else "UNAVAILABLE"
    )
    return WindowsTopologySnapshot(
        processor_group_count=group_count,
        active_processors_per_group=active_counts,
        numa_nodes=numa_nodes,
        physical_cores=cores,
        current_thread_group=int(affinity.Group) if has_thread_affinity else None,
        current_thread_affinity_mask=int(affinity.Mask) if has_thread_affinity else None,
        process_available_global_ids=available,
        cppc_status=cppc_status,
        cppc_evidence=evidence,
    )
