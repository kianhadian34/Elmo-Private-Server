#!/usr/bin/env python3
"""Guard a whole range of the text heap and report the code that writes into it.

The single-page walk found nothing, which means text is written outside the anchor's neighbourhood. This guards a
contiguous range in one `VirtualProtectEx` call, so any write anywhere inside it traps and yields the writing
instruction — the text setter we are hunting.

Protocol per hit: report (access type, fault address, instruction pointer), remove the guard, single-step the faulting
thread, then re-arm the page.

Usage:
    python MakiDamageMeter/probes/text_range_trap.py --range-mb 16 --seconds 45
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import sys
import time
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import winmem  # noqa: E402

kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
for fn in ("DebugActiveProcess", "DebugActiveProcessStop", "WaitForDebugEvent", "DebugSetProcessKillOnExit",
           "VirtualProtectEx", "GetThreadContext", "SetThreadContext"):
    getattr(kernel32, fn).restype = wt.BOOL

DBG_CONTINUE = 0x00010002
EXCEPTION_GUARD_PAGE = 0x80000001
EXCEPTION_SINGLE_STEP = 0x80000004
PAGE_READWRITE = 0x04
PAGE_GUARD = 0x100
CTX = ctypes.create_string_buffer(1232)
TRAP = 0x100


def ctx_get(buf, off):
    return ctypes.c_uint32.from_buffer(buf, off).value


def ctx_set(buf, off, value):
    ctypes.c_uint32.from_buffer(buf, off).value = value & 0xFFFFFFFF


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--range-mb", type=int, default=16)
    parser.add_argument("--seconds", type=float, default=45)
    parser.add_argument("--max-hits", type=int, default=25)
    args = parser.parse_args()

    pid = winmem.standalone_pid()
    process = winmem.Process(pid, operation=True)
    anchor_hits = process.scan_bytes("</color>/".encode("utf-16-le"), limit=3)
    if not anchor_hits:
        raise SystemExit("no text anchor found")
    anchor = anchor_hits[0]
    size = args.range_mb * 1024 * 1024
    base = max(0, (anchor & ~0xFFF) - size // 2)
    print(f"pid {pid}  anchor 0x{anchor:012X}  guarding 0x{base:012X}..0x{base+size:012X}", file=sys.stderr)

    kernel32.DebugSetProcessKillOnExit(False)
    if not kernel32.DebugActiveProcess(pid):
        raise SystemExit(f"attach failed {ctypes.get_last_error()}")

    old = wt.DWORD(0)

    def arm_range():
        return bool(kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(base), size,
                                              PAGE_READWRITE | PAGE_GUARD, ctypes.byref(old)))

    def arm_page(address):
        page = address & ~0xFFF
        kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000,
                                  PAGE_READWRITE | PAGE_GUARD, ctypes.byref(old))

    def disarm_page(address):
        page = address & ~0xFFF
        kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000, PAGE_READWRITE, ctypes.byref(old))

    arm_range()
    event = ctypes.create_string_buffer(512)
    deadline = time.time() + args.seconds
    hits = 0
    writes: Counter[str] = Counter()
    traced_thread = None

    try:
        while time.time() < deadline and hits < args.max_hits:
            if not kernel32.WaitForDebugEvent(ctypes.byref(event), 200):
                continue
            code = int.from_bytes(event.raw[0:4], "little")
            tid = int.from_bytes(event.raw[8:12], "little")
            status = DBG_CONTINUE

            if code == 1:
                rec = event.raw[16:168]
                exc = int.from_bytes(rec[0:4], "little")
                rip = int.from_bytes(rec[16:24], "little")
                info0 = int.from_bytes(rec[32:40], "little")
                fault = int.from_bytes(rec[40:48], "little")

                if exc == EXCEPTION_GUARD_PAGE and info0 == 1:      # write only
                    hits += 1
                    writes[f"0x{rip:012X}"] += 1
                    print(f"hit {hits:2d}  write @0x{fault:012X}  ip 0x{rip:012X}  page 0x{fault & ~0xFFF:012X}",
                          flush=True)
                    ctx = ctypes.create_string_buffer(1232)
                    ctx_set(ctx, 0x30, 0x0010001F)
                    th = kernel32.OpenThread(0x0008 | 0x0010, False, tid)
                    if th:
                        kernel32.GetThreadContext(th, ctypes.byref(ctx))
                        ctx_set(ctx, 0x44, ctx_get(ctx, 0x44) | TRAP)
                        kernel32.SetThreadContext(th, ctypes.byref(ctx))
                        kernel32.CloseHandle(th)
                        traced_thread = tid
                        disarm_page(fault)
                elif exc == EXCEPTION_SINGLE_STEP and tid == traced_thread:
                    ctx = ctypes.create_string_buffer(1232)
                    ctx_set(ctx, 0x30, 0x0010001F)
                    th = kernel32.OpenThread(0x0008 | 0x0010, False, tid)
                    if th:
                        kernel32.GetThreadContext(th, ctypes.byref(ctx))
                        ctx_set(ctx, 0x44, ctx_get(ctx, 0x44) & ~TRAP)
                        kernel32.SetThreadContext(th, ctypes.byref(ctx))
                        kernel32.CloseHandle(th)
                    traced_thread = None
                elif exc == EXCEPTION_GUARD_PAGE:
                    # a read or execute on the guarded range: step past it without re-arming that page forever
                    disarm_page(fault)
                else:
                    status = 0x80010001
            kernel32.ContinueDebugEvent(int.from_bytes(event.raw[4:8], "little"), tid, status)
    finally:
        kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(base), size, PAGE_READWRITE, ctypes.byref(old))
        kernel32.DebugActiveProcessStop(pid)

    print(f"\ndetached after {hits} write(s)", file=sys.stderr)
    for ip, count in writes.most_common(8):
        print(f"  writer ip {ip}  x{count}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
