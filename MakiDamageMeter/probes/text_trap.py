#!/usr/bin/env python3
"""Trap the code that touches a live UI text buffer.

Attaches as a debugger, marks the page holding a known text buffer as a guard page, and logs the instruction pointer of
every access with its type (read / write / execute). The page is re-armed after each hit with the standard
guard-page protocol (set trap flag, single-step, restore).

This is the feasibility spike for a live combat log: if the writes come from one function, that function is the text
setter and can be hooked once for every string the game renders — damage numbers, buff names, event banners.

Safety: bounded by `--max-hits` and `--seconds`, the page protection is restored on exit, and the process is detached
rather than killed (`DebugSetProcessKillOnExit(False)`).

Usage:
    python MakiDamageMeter/probes/text_trap.py --seconds 15 --max-hits 30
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
kernel32.DebugActiveProcess.restype = wt.BOOL
kernel32.DebugActiveProcessStop.restype = wt.BOOL
kernel32.WaitForDebugEvent.restype = wt.BOOL
kernel32.DebugSetProcessKillOnExit.restype = wt.BOOL
kernel32.VirtualProtectEx.restype = wt.BOOL
kernel32.GetThreadContext.restype = wt.BOOL

DBG_CONTINUE = 0x00010002
EXCEPTION_GUARD_PAGE = 0x80000001
EXCEPTION_SINGLE_STEP = 0x80000004
PAGE_READWRITE = 0x04
PAGE_GUARD = 0x100
CONTEXT_SIZE = 1232
CONTEXT_FLAGS = 0x30
EFLAGS_OFFSET = 0x44
RIP_OFFSET = 0xF8
TRAP_FLAG = 0x100
THREAD_GET_CONTEXT = 0x0008
THREAD_SET_CONTEXT = 0x0010

ACCESS = {0: "read", 1: "write", 8: "execute"}


def ctx_get(context, offset: int) -> int:
    return ctypes.c_uint32.from_buffer(context, offset).value


def ctx_set(context, offset: int, value: int) -> None:
    ctypes.c_uint32.from_buffer(context, offset).value = value & 0xFFFFFFFF


def text_anchor(process: winmem.Process) -> int | None:
    """A live UI text buffer to guard: any rendered 'value/max' string."""
    for pattern in ("</color>/".encode("utf-16-le"), "Damage Stats".encode("utf-16-le")):
        hits = process.scan_bytes(pattern, limit=5)
        if hits:
            return hits[0]
    return None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--seconds", type=float, default=15)
    parser.add_argument("--max-hits", type=int, default=30)
    parser.add_argument("--walk", action="store_true",
                        help="guard pages one at a time around the text heap until one is written to")
    parser.add_argument("--dwell", type=float, default=0.6, help="seconds per page while walking")
    args = parser.parse_args()

    pid = winmem.standalone_pid()
    process = winmem.Process(pid, operation=True)
    anchor = text_anchor(process)
    if anchor is None:
        raise SystemExit("no live text buffer found — open a screen with numbers on it")

    base_page = anchor & ~0xFFF
    page = base_page
    print(f"pid {pid}  anchor 0x{anchor:012X}  start page 0x{page:012X}"
          + ("  (walking)" if args.walk else ""), file=sys.stderr)

    kernel32.DebugSetProcessKillOnExit(False)
    if not kernel32.DebugActiveProcess(pid):
        raise SystemExit(f"attach failed: {ctypes.get_last_error()}")

    handle = process.handle
    old = wt.DWORD(0)

    def arm() -> bool:
        return bool(kernel32.VirtualProtectEx(handle, ctypes.c_void_p(page), 0x1000,
                                              PAGE_READWRITE | PAGE_GUARD, ctypes.byref(old)))

    def disarm() -> None:
        kernel32.VirtualProtectEx(handle, ctypes.c_void_p(page), 0x1000, PAGE_READWRITE, ctypes.byref(old))

    arm()
    event = ctypes.create_string_buffer(512)
    deadline = time.time() + args.seconds
    hits = 0
    sightings: Counter[str] = Counter()
    guarded_thread: int | None = None

    next_walk = time.time() + args.dwell
    try:
        while time.time() < deadline and hits < args.max_hits:
            if not kernel32.WaitForDebugEvent(ctypes.byref(event), 120):
                if args.walk and time.time() > next_walk and hits == 0:
                    disarm()
                    page += 0x1000
                    if page > base_page + 0x800000:      # 8 MB ahead, then wrap back
                        page = base_page - 0x800000
                    arm()
                    next_walk = time.time() + args.dwell
                continue

            code = int.from_bytes(event.raw[0:4], "little")
            tid = int.from_bytes(event.raw[8:12], "little")
            status = DBG_CONTINUE

            if code == 1:                                   # EXCEPTION_DEBUG_INFO
                rec = event.raw[16:16 + 152]
                exception_code = int.from_bytes(rec[0:4], "little")
                info0 = int.from_bytes(rec[32:40], "little")
                info1 = int.from_bytes(rec[40:48], "little")
                address = int.from_bytes(rec[16:24], "little")

                if exception_code == EXCEPTION_GUARD_PAGE:
                    hits += 1
                    kind = ACCESS.get(info0, f"access{info0}")
                    if args.walk and info0 == 1:
                        print(f"        ^ write found on page 0x{page:012X} — staying here", flush=True)
                    fault = info1
                    sightings[f"{kind} @ 0x{fault:012X}"] += 1
                    print(f"hit {hits:2d}  thread {tid}  {kind:<8} fault 0x{fault:012X}  ip 0x{address:012X}", flush=True)

                    # step one instruction with the guard removed, then re-arm on the single-step
                    context = ctypes.create_string_buffer(CONTEXT_SIZE)
                    ctx_set(context, CONTEXT_FLAGS, 0x0010001F)
                    thread = kernel32.OpenThread(THREAD_GET_CONTEXT | THREAD_SET_CONTEXT, False, tid)
                    if thread:
                        kernel32.GetThreadContext(thread, ctypes.byref(context))
                        ctx_set(context, EFLAGS_OFFSET, ctx_get(context, EFLAGS_OFFSET) | TRAP_FLAG)
                        kernel32.SetThreadContext(thread, ctypes.byref(context))
                        kernel32.CloseHandle(thread)
                        guarded_thread = tid
                        disarm()
                elif exception_code == EXCEPTION_SINGLE_STEP and tid == guarded_thread:
                    context = ctypes.create_string_buffer(CONTEXT_SIZE)
                    ctx_set(context, CONTEXT_FLAGS, 0x0010001F)
                    thread = kernel32.OpenThread(THREAD_GET_CONTEXT | THREAD_SET_CONTEXT, False, tid)
                    if thread:
                        kernel32.GetThreadContext(thread, ctypes.byref(context))
                        ctx_set(context, EFLAGS_OFFSET, ctx_get(context, EFLAGS_OFFSET) & ~TRAP_FLAG)
                        kernel32.SetThreadContext(thread, ctypes.byref(context))
                        kernel32.CloseHandle(thread)
                    guarded_thread = None
                    arm()
                else:
                    status = 0x80010001                      # not handled

            kernel32.ContinueDebugEvent(
                int.from_bytes(event.raw[4:8], "little"), tid, status)
    finally:
        disarm()
        kernel32.DebugActiveProcessStop(pid)

    print(f"\ndetached after {hits} guard hit(s)", file=sys.stderr)
    for key, count in sightings.most_common(10):
        print(f"  {key:<40} x{count}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
