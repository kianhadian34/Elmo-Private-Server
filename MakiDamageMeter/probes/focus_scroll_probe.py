#!/usr/bin/env python3
"""Does the Damage Stats list scroll only when the game has focus?

Injected wheels and posted messages both failed to move the list while the game sat behind other windows. This probe
focuses the game briefly, wheels up, reads the visible units, then restores the previously-focused window.

Wheel only — no clicks, no keys. The previous foreground window is captured first and restored at the end.

Usage:
    python MakiDamageMeter/probes/focus_scroll_probe.py
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import autowatch  # noqa: E402
import ocr_stats  # noqa: E402
import wincap  # noqa: E402

user32 = ctypes.WinDLL("user32", use_last_error=True)
MOUSEEVENTF_WHEEL = 0x0800


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wt.LONG), ("dy", wt.LONG), ("mouseData", wt.DWORD),
                ("dwFlags", wt.DWORD), ("time", wt.DWORD), ("dwExtraInfo", ctypes.POINTER(wt.ULONG))]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wt.DWORD), ("mi", MOUSEINPUT)]


def wheel(amount: int, times: int) -> None:
    for _ in range(times):
        event = INPUT(type=0, mi=MOUSEINPUT(0, 0, amount & 0xFFFFFFFF, MOUSEEVENTF_WHEEL, 0, None))
        user32.SendInput(1, ctypes.byref(event), ctypes.sizeof(INPUT))
        time.sleep(0.08)


def read(tag: str) -> None:
    hwnd, rect = wincap.game_window()
    image = wincap.grab(hwnd, rect)
    parsed = ocr_stats.parse(ocr_stats.ocr_image(autowatch.crop_dialog(image)))
    names = [u["name"] for u in parsed.get("units", [])]
    print(f"{tag:<24} {names}", flush=True)


def main() -> int:
    previous = user32.GetForegroundWindow()
    hwnd, _ = wincap.game_window()
    try:
        read("before focus")
        user32.SetForegroundWindow(hwnd)
        time.sleep(0.5)
        wheel(120, 8)
        time.sleep(0.5)
        read("focus + wheel UP x8")
        wheel(-120, 8)
        time.sleep(0.5)
        read("focus + wheel DOWN x8")
    finally:
        user32.SetForegroundWindow(previous)
        print("focus restored", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
