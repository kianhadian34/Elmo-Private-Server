#!/usr/bin/env python3
"""Can we attach a debugger to the client at all?

Before building any trap, establish that the process will accept a debugger. This attaches, drains debug events for a few
seconds, prints what it saw, and detaches cleanly (`DebugActiveProcessStop` + `DebugSetProcessKillOnExit(False)` so a
detach never kills the game).

No breakpoints, no memory writes — this only proves the door opens.

Usage:
    python MakiDamageMeter/probes/debug_attach.py --seconds 5
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import winmem  # noqa: E402

kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
kernel32.DebugActiveProcess.restype = wt.BOOL
kernel32.DebugActiveProcessStop.restype = wt.BOOL
kernel32.WaitForDebugEvent.restype = wt.BOOL
kernel32.DebugSetProcessKillOnExit.restype = wt.BOOL

DBG_CONTINUE = 0x00010002
DBG_EXCEPTION_NOT_HANDLED = 0x80010001

EVENT_NAMES = {
    1: "EXCEPTION", 2: "CREATE_THREAD", 3: "CREATE_PROCESS", 4: "EXIT_THREAD", 5: "EXIT_PROCESS",
    6: "LOAD_DLL", 7: "UNLOAD_DLL", 8: "OUTPUT_DEBUG_STRING", 9: "RIP_EVENT",
}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--seconds", type=float, default=5)
    args = parser.parse_args()

    pid = winmem.standalone_pid()
    print(f"target pid {pid}", file=sys.stderr)

    kernel32.DebugSetProcessKillOnExit(False)
    if not kernel32.DebugActiveProcess(pid):
        print(f"DebugActiveProcess failed: {ctypes.get_last_error()} — an anti-debug guard, or run elevated",
              file=sys.stderr)
        return 1
    print("attached", file=sys.stderr)

    event = ctypes.create_string_buffer(512)
    counts: dict[int, int] = {}
    deadline = time.time() + args.seconds

    try:
        while time.time() < deadline:
            if not kernel32.WaitForDebugEvent(ctypes.byref(event), 400):
                continue
            code = int.from_bytes(event.raw[0:4], "little")
            counts[code] = counts.get(code, 0) + 1
            kernel32.ContinueDebugEvent(
                int.from_bytes(event.raw[4:8], "little"),
                int.from_bytes(event.raw[8:12], "little"),
                DBG_CONTINUE if code != 1 else DBG_EXCEPTION_NOT_HANDLED,
            )
    finally:
        kernel32.DebugActiveProcessStop(pid)

    print("detached", file=sys.stderr)
    for code, count in sorted(counts.items()):
        print(f"  {EVENT_NAMES.get(code, code):<24} {count}")
    print(f"\ntotal events: {sum(counts.values())}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
