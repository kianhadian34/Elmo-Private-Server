#!/usr/bin/env python3
"""Which mechanism actually scrolls the Damage Stats list?

Posted `WM_MOUSEWHEEL` scrolled it once, then stopped responding to upward wheels. This probe compares the posted message
against real input injection (`SendInput` + `MOUSEEVENTF_WHEEL`) and prints the unit names visible after each, so the
watcher can use whichever mechanism the client honours.

No clicks are ever sent — wheel only. The pointer is parked over the dialog for the duration and restored afterwards.

Usage:
    python MakiDamageMeter/probes/wheel_probe.py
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
INPUT_MOUSE = 0
WM_MOUSEWHEEL = 0x020A


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wt.LONG), ("dy", wt.LONG), ("mouseData", wt.DWORD),
                ("dwFlags", wt.DWORD), ("time", wt.DWORD), ("dwExtraInfo", ctypes.POINTER(wt.ULONG))]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wt.DWORD), ("mi", MOUSEINPUT)]


class POINT(ctypes.Structure):
    _fields_ = [("x", wt.LONG), ("y", wt.LONG)]


def send_wheel(amount: int, times: int = 1) -> None:
    for _ in range(times):
        inp = INPUT(type=INPUT_MOUSE, mi=MOUSEINPUT(0, 0, amount & 0xFFFFFFFF, MOUSEEVENTF_WHEEL, 0, None))
        user32.SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))
        time.sleep(0.08)


def post_wheel(hwnd, rect, amount: int, times: int = 1) -> None:
    for _ in range(times):
        x = rect.left + (rect.right - rect.left) // 2
        y = rect.top + (rect.bottom - rect.top) // 2
        wparam = (amount & 0xFFFF) << 16
        user32.PostMessageW(hwnd, WM_MOUSEWHEEL, wparam, (y << 16) | (x & 0xFFFF))
        time.sleep(0.08)


def units(hwnd, rect, tag: str) -> list[str]:
    image = wincap.grab(hwnd, rect)
    parsed = ocr_stats.parse(ocr_stats.ocr_image(autowatch.crop_dialog(image)))
    names = [u["name"] for u in parsed.get("units", [])]
    total = parsed.get("damage_dealt_total")
    print(f"{tag:<26} {names}  (total {total})", flush=True)
    return names


def main() -> int:
    hwnd, rect = wincap.game_window()
    origin = POINT()
    user32.GetCursorPos(ctypes.byref(origin))
    try:
        x = rect.left + (rect.right - rect.left) // 2
        y = rect.top + (rect.bottom - rect.top) // 2
        user32.SetCursorPos(x, y)
        time.sleep(0.15)

        units(hwnd, rect, "start")
        post_wheel(hwnd, rect, 120, 6)
        time.sleep(0.4)
        units(hwnd, rect, "posted  UP x6")
        post_wheel(hwnd, rect, -120, 6)
        time.sleep(0.4)
        units(hwnd, rect, "posted  DOWN x6")

        send_wheel(120, 6)
        time.sleep(0.4)
        units(hwnd, rect, "SendInput UP x6")
        send_wheel(-120, 6)
        time.sleep(0.4)
        units(hwnd, rect, "SendInput DOWN x6")
    finally:
        user32.SetCursorPos(origin.x, origin.y)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
