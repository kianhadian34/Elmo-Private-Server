#!/usr/bin/env python3
"""Minimal read-only Windows process-memory API for the MakiDamageMeter collector.

No writes, ever: the handle is `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` and this module exposes no write
function. Process selection is by **path**, because Steam retail and our standalone are both `GF2_Exilium.exe`.
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import struct

PROCESS_QUERY_INFORMATION = 0x0400
PROCESS_VM_READ = 0x0010

MEM_COMMIT = 0x1000
PAGE_READWRITE = 0x04
PAGE_WRITECOPY = 0x08
PAGE_EXECUTE_READWRITE = 0x40
PAGE_EXECUTE_WRITECOPY = 0x80
PAGE_GUARD = 0x100

READABLE = (PAGE_READWRITE, PAGE_WRITECOPY, PAGE_EXECUTE_READWRITE, PAGE_EXECUTE_WRITECOPY)
CHUNK = 4 * 1024 * 1024

_k32 = ctypes.WinDLL("kernel32", use_last_error=True)


class MEMORY_BASIC_INFORMATION64(ctypes.Structure):
    _fields_ = [
        ("BaseAddress", ctypes.c_ulonglong),
        ("AllocationBase", ctypes.c_ulonglong),
        ("AllocationProtect", wt.DWORD),
        ("__alignment1", wt.DWORD),
        ("RegionSize", ctypes.c_ulonglong),
        ("State", wt.DWORD),
        ("Protect", wt.DWORD),
        ("Type", wt.DWORD),
        ("__alignment2", wt.DWORD),
    ]


_k32.OpenProcess.restype = wt.HANDLE
_k32.VirtualQueryEx.restype = ctypes.c_size_t
_k32.ReadProcessMemory.restype = wt.BOOL


def standalone_pid(path_marker: str = "Exilium Standalone Global") -> int:
    import psutil

    found = []
    for proc in psutil.process_iter(["pid", "name", "exe"]):
        try:
            if (proc.info["name"] or "").lower() != "gf2_exilium.exe":
                continue
            found.append((proc.info["pid"], proc.info["exe"] or ""))
        except (psutil.NoSuchProcess, psutil.AccessDenied):
            continue

    ours = [(pid, exe) for pid, exe in found if path_marker.lower() in exe.lower()]
    if not ours:
        listing = "\n".join(f"  {pid}  {exe}" for pid, exe in found) or "  (none)"
        raise SystemExit(f"no client under {path_marker!r}:\n{listing}")
    return ours[0][0]


class Process:
    def __init__(self, pid: int):
        self.pid = pid
        self.handle = _k32.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, False, pid)
        if not self.handle:
            raise SystemExit(f"OpenProcess({pid}) failed: {ctypes.get_last_error()}")

    def regions(self):
        address = 0
        mbi = MEMORY_BASIC_INFORMATION64()
        while _k32.VirtualQueryEx(self.handle, ctypes.c_void_p(address), ctypes.byref(mbi), ctypes.sizeof(mbi)):
            if mbi.State == MEM_COMMIT and mbi.Protect in READABLE and not mbi.Protect & PAGE_GUARD:
                yield mbi.BaseAddress, mbi.RegionSize
            address = mbi.BaseAddress + mbi.RegionSize
            if address > 0x7FFFFFFF0000:
                break

    def read(self, address: int, size: int) -> bytes | None:
        buf = ctypes.create_string_buffer(size)
        got = ctypes.c_size_t(0)
        if not _k32.ReadProcessMemory(self.handle, ctypes.c_void_p(address), buf, size, ctypes.byref(got)):
            return None
        return buf.raw[: got.value]

    def read_i32(self, address: int) -> int | None:
        raw = self.read(address, 4)
        return struct.unpack("<i", raw)[0] if raw and len(raw) == 4 else None

    def scan_bytes(self, pattern: bytes, limit: int = 2000) -> list[int]:
        """Every address holding this byte pattern (4- or 8-byte values, pairs, floats)."""
        hits: list[int] = []
        for base, size in self.regions():
            if len(hits) >= limit:
                break
            offset = 0
            while offset < size and len(hits) < limit:
                data = self.read(base + offset, min(CHUNK, size - offset))
                if data:
                    pos = data.find(pattern)
                    while pos >= 0 and len(hits) < limit:
                        hits.append(base + offset + pos)
                        pos = data.find(pattern, pos + 1)
                offset += CHUNK
        return hits

    def scan(self, value: int, limit: int = 500) -> list[int]:
        pattern = struct.pack("<I", value & 0xFFFFFFFF)
        hits: list[int] = []
        for base, size in self.regions():
            if len(hits) >= limit:
                break
            offset = 0
            while offset < size and len(hits) < limit:
                data = self.read(base + offset, min(CHUNK, size - offset))
                if data:
                    pos = data.find(pattern)
                    while pos >= 0 and len(hits) < limit:
                        hits.append(base + offset + pos)
                        pos = data.find(pattern, pos + 4)
                offset += CHUNK
        return hits
