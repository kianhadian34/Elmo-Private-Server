#!/usr/bin/env python3
"""Find a page of game memory that is genuinely being written, then trap its writer.

Guarding a guessed region produced no exceptions — the region was cold. This finds a hot page empirically: read the heap,
wait, read it again, and keep the pages whose contents changed. Then guard one of those and report the instruction that
writes to it.

Usage:
    python MakiDamageMeter/probes/hot_page_trap.py --range-mb 32 --seconds 40
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import sys
import time
import zlib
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
TRAP = 0x100


def ctx_get(buf, off): return ctypes.c_uint32.from_buffer(buf, off).value
def ctx_set(buf, off, v): ctypes.c_uint32.from_buffer(buf, off).value = v & 0xFFFFFFFF


def hot_pages(process, base: int, size: int, wait: float = 1.0, limit: int = 32) -> list[int]:
    first = {}
    step = 0x1000
    address = base
    while address < base + size:
        data = process.read(address, step)
        if data:
            first[address] = zlib.crc32(data)
        address += step

    time.sleep(wait)

    hot = []
    address = base
    while address < base + size:
        data = process.read(address, step)
        if data and address in first and zlib.crc32(data) != first[address]:
            hot.append(address)
        address += step
    return hot[:limit]


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--range-mb", type=int, default=32)
    parser.add_argument("--seconds", type=float, default=40)
    parser.add_argument("--max-hits", type=int, default=15)
    args = parser.parse_args()

    pid = winmem.standalone_pid()
    process = winmem.Process(pid, operation=True)
    anchors = process.scan_bytes("</color>/".encode("utf-16-le"), limit=1)
    if not anchors:
        raise SystemExit("no text anchor")
    size = args.range_mb * 1024 * 1024
    base = max(0, (anchors[0] & ~0xFFF) - size // 2)

    print(f"looking for hot pages in 0x{base:012X}..0x{base+size:012X}", file=sys.stderr)
    hot = hot_pages(process, base, size)
    if not hot:
        raise SystemExit("no page changed in 1 s — is the game idle? run this during combat")
    print(f"{len(hot)} hot page(s): " + ", ".join(f"0x{p:012X}" for p in hot), file=sys.stderr)

    kernel32.DebugSetProcessKillOnExit(False)
    if not kernel32.DebugActiveProcess(pid):
        raise SystemExit(f"attach failed {ctypes.get_last_error()}")

    old = wt.DWORD(0)
    armed = set()

    def arm(page):
        if kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000,
                                     PAGE_READWRITE | PAGE_GUARD, ctypes.byref(old)):
            armed.add(page)

    def disarm(page):
        kernel32.VirtualProtectEx(process.handle, ctypes.c_void_p(page), 0x1000, PAGE_READWRITE, ctypes.byref(old))
        armed.discard(page)

    for page in hot:
        arm(page)

    event = ctypes.create_string_buffer(512)
    deadline = time.time() + args.seconds
    hits = 0
    seen = {}
    traced = None
    rearm = None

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
                if exc == EXCEPTION_GUARD_PAGE and info0 == 1:
                    # Is this a text write? Read around the fault and look for a UTF-16 ASCII run.
                    window = process.read(max(0, fault - 64), 256) or b""
                    is_text = False
                    run = 0
                    for i in range(0, len(window) - 1, 2):
                        ch = window[i]
                        if 32 <= ch < 127 and window[i + 1] == 0:
                            run += 1
                            if run >= 4:
                                is_text = True
                                break
                        else:
                            run = 0
                    if not is_text:
                        # Not a string write. Step past it and KEEP the page armed — disarming here used to kill every
                        # page on its first ordinary write, which is why a combat window reported zero text hits.
                        ctx_skip = ctypes.create_string_buffer(1232)
                        ctx_set(ctx_skip, 0x30, 0x0010001F)
                        th_skip = kernel32.OpenThread(0x0008 | 0x0010, False, tid)
                        if th_skip:
                            kernel32.GetThreadContext(th_skip, ctypes.byref(ctx_skip))
                            ctx_set(ctx_skip, 0x44, ctx_get(ctx_skip, 0x44) | TRAP)
                            kernel32.SetThreadContext(th_skip, ctypes.byref(ctx_skip))
                            kernel32.CloseHandle(th_skip)
                        traced = tid
                        rearm = fault & ~0xFFF
                        continue

                    hits += 1
                    page = fault & ~0xFFF
                    seen[rip] = seen.get(rip, 0) + 1
                    print(f"hit {hits:2d}  WRITE page 0x{page:012X} fault 0x{fault:012X}  writer ip 0x{rip:012X}",
                          flush=True)

                    # who called the copy? read the stack and keep code addresses in the game's module range
                    stack_ctx = ctypes.create_string_buffer(1232)
                    ctx_set(stack_ctx, 0x30, 0x0010001F)
                    th2 = kernel32.OpenThread(0x0008, False, tid)
                    if th2:
                        kernel32.GetThreadContext(th2, ctypes.byref(stack_ctx))
                        kernel32.CloseHandle(th2)
                        rsp = int.from_bytes(stack_ctx[0x98:0xA0], "little")
                        stack = process.read(rsp, 0x400) or b""
                        frames = []
                        for off in range(0, len(stack) - 7, 8):
                            value = int.from_bytes(stack[off:off + 8], "little")
                            if 0x180000000 <= value < 0x1C000000:      # GameAssembly.dll image range
                                frames.append(value)
                        if frames:
                            print("        callers in GameAssembly: " + ", ".join(f"0x{v:012X}" for v in frames[:6]),
                                  flush=True)
                    ctx = ctypes.create_string_buffer(1232)
                    ctx_set(ctx, 0x30, 0x0010001F)
                    th = kernel32.OpenThread(0x0008 | 0x0010, False, tid)
                    if th:
                        kernel32.GetThreadContext(th, ctypes.byref(ctx))
                        ctx_set(ctx, 0x44, ctx_get(ctx, 0x44) | TRAP)
                        kernel32.SetThreadContext(th, ctypes.byref(ctx))
                        kernel32.CloseHandle(th)
                        traced = tid
                        rearm = page
                        disarm(page)
                elif exc == EXCEPTION_SINGLE_STEP and tid == traced:
                    ctx = ctypes.create_string_buffer(1232)
                    ctx_set(ctx, 0x30, 0x0010001F)
                    th = kernel32.OpenThread(0x0008 | 0x0010, False, tid)
                    if th:
                        kernel32.GetThreadContext(th, ctypes.byref(ctx))
                        ctx_set(ctx, 0x44, ctx_get(ctx, 0x44) & ~TRAP)
                        kernel32.SetThreadContext(th, ctypes.byref(ctx))
                        kernel32.CloseHandle(th)
                    traced = None
                    if rearm is not None:
                        arm(rearm)
                        rearm = None
                elif exc == EXCEPTION_GUARD_PAGE:
                    disarm(fault & ~0xFFF)
                else:
                    status = 0x80010001
            kernel32.ContinueDebugEvent(int.from_bytes(event.raw[4:8], "little"), tid, status)
    finally:
        for page in list(armed):
            disarm(page)
        kernel32.DebugActiveProcessStop(pid)

    print(f"\ndetached after {hits} write(s)", file=sys.stderr)
    for ip, count in sorted(seen.items(), key=lambda kv: -kv[1])[:8]:
        print(f"  writer ip 0x{ip:012X}  x{count}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
