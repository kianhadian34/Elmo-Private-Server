#!/usr/bin/env python3
"""Is the guard page actually applied, and are debug events arriving at all?

Two failures look identical from outside ("no hits"): the protection never took, or the debugger is not receiving
exceptions. This prints the page's protection after arming and counts every debug event for a few seconds, which
separates the two cases.

Usage:
    python MakiDamageMeter/probes/guard_diag.py
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import sys
import time
import zlib
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import winmem  # noqa: E402

k = ctypes.WinDLL("kernel32", use_last_error=True)
for fn in ("DebugActiveProcess", "DebugActiveProcessStop", "WaitForDebugEvent", "VirtualProtectEx", "VirtualQueryEx"):
    getattr(k, fn).restype = wt.BOOL

PAGE_GUARD = 0x100
PAGE_READWRITE = 0x04


class MBI(ctypes.Structure):
    _fields_ = [("BaseAddress", ctypes.c_ulonglong), ("AllocationBase", ctypes.c_ulonglong),
                ("AllocationProtect", wt.DWORD), ("__a", wt.DWORD), ("RegionSize", ctypes.c_ulonglong),
                ("State", wt.DWORD), ("Protect", wt.DWORD), ("Type", wt.DWORD), ("__b", wt.DWORD)]


def main() -> int:
    pid = winmem.standalone_pid()
    process = winmem.Process(pid, operation=True)
    anchor = process.scan_bytes("</color>/".encode("utf-16-le"), limit=1)[0]
    base = max(0, (anchor & ~0xFFF) - 0x1000000)

    first = {}
    address = base
    while address < base + 0x2000000:
        data = process.read(address, 0x1000)
        if data:
            first[address] = zlib.crc32(data)
        address += 0x1000

    time.sleep(1.0)

    hot = []
    address = base
    while address < base + 0x2000000:
        data = process.read(address, 0x1000)
        if data and address in first and zlib.crc32(data) != first[address]:
            hot.append(address)
        address += 0x1000

    print(f"hot pages found: {len(hot)}", file=sys.stderr)
    if not hot:
        raise SystemExit("no page changed in 1 s — the game looks idle")

    page = hot[0]
    old = wt.DWORD(0)
    ok = k.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000, PAGE_READWRITE | PAGE_GUARD,
                            ctypes.byref(old))
    info = MBI()
    k.VirtualQueryEx(process.handle, ctypes.c_void_p(page), ctypes.byref(info), ctypes.sizeof(info))
    print(f"page 0x{page:012X}: VirtualProtectEx={ok} previous=0x{old.value:X} now=0x{info.Protect:X} "
          f"guard={bool(info.Protect & PAGE_GUARD)}")

    if not k.DebugActiveProcess(pid):
        raise SystemExit(f"attach failed: {ctypes.get_last_error()}")
    k.DebugSetProcessKillOnExit(False)

    event = ctypes.create_string_buffer(512)
    counts: Counter[int] = Counter()
    deadline = time.time() + 6
    while time.time() < deadline:
        if not k.WaitForDebugEvent(ctypes.byref(event), 200):
            continue
        code = int.from_bytes(event.raw[0:4], "little")
        counts[code] += 1
        k.ContinueDebugEvent(int.from_bytes(event.raw[4:8], "little"),
                             int.from_bytes(event.raw[8:12], "little"), 0x00010002)

    k.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000, PAGE_READWRITE, ctypes.byref(old))
    k.DebugActiveProcessStop(pid)

    names = {1: "EXCEPTION", 2: "CREATE_THREAD", 3: "CREATE_PROCESS", 4: "EXIT_THREAD", 5: "EXIT_PROCESS",
             6: "LOAD_DLL", 7: "UNLOAD_DLL", 8: "OUTPUT_DEBUG_STRING"}
    print("debug events:", {names.get(c, c): n for c, n in counts.items()})
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
