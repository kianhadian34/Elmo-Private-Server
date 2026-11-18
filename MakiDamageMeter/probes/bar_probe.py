#!/usr/bin/env python3
"""Find and measure the game's HP bars from the screen (read-only, pixel-based).

Why pixels: every memory route tried for battle HP failed — the per-doll records do not update, the enemy's HP exists
only as text, and that text is a cached copy. The bar, by contrast, is *what the player sees*, and its filled fraction
is the HP fraction by construction.

Method: grab the game window, scan for long horizontal runs of bar-coloured pixels, report each run's geometry. The
enemy's bar is the long red run above the target's portrait; once its zero-width and full-width are measured, damage
between two captures is a subtraction.

Usage:
    python MakiDamageMeter/probes/bar_probe.py --save bars.png
    python MakiDamageMeter/probes/bar_probe.py --min-length 120 --dominant red
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import sys
from pathlib import Path

import ctypes.wintypes as wt2
from PIL import Image

user32 = ctypes.WinDLL("user32", use_last_error=True)
user32.GetWindowRect.restype = wt.BOOL
user32.GetClientRect.restype = wt.BOOL
user32.IsWindowVisible.restype = wt.BOOL


class RECT(ctypes.Structure):
    _fields_ = [("left", wt.LONG), ("top", wt.LONG), ("right", wt.LONG), ("bottom", wt.LONG)]


def game_window():
    """The standalone client's top-level window, matched by process path (Steam retail shares the image name)."""
    import psutil

    pids = []
    for proc in psutil.process_iter(["pid", "name", "exe"]):
        try:
            if (proc.info["name"] or "").lower() == "gf2_exilium.exe" and \
                    "exilium standalone" in (proc.info["exe"] or "").lower():
                pids.append(proc.info["pid"])
        except (psutil.NoSuchProcess, psutil.AccessDenied):
            continue

    if not pids:
        raise SystemExit("standalone client not running")

    found = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def callback(hwnd, _):
        pid = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        if pid.value in pids and user32.IsWindowVisible(hwnd):
            rect = RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(rect))
            width, height = rect.right - rect.left, rect.bottom - rect.top
            if width > 400 and height > 300:
                found.append((width * height, hwnd, rect))
        return True

    user32.EnumWindows(callback, 0)
    if not found:
        raise SystemExit("no visible game window")
    found.sort(reverse=True)
    _, hwnd, rect = found[0]
    return hwnd, rect


gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)
PW_RENDERFULLCONTENT = 0x2
SRCCOPY = 0x00CC0020


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [("biSize", wt.DWORD), ("biWidth", wt.LONG), ("biHeight", wt.LONG),
                ("biPlanes", wt.WORD), ("biBitCount", wt.WORD), ("biCompression", wt.DWORD),
                ("biSizeImage", wt.DWORD), ("biXPelsPerMeter", wt.LONG), ("biYPelsPerMeter", wt.LONG),
                ("biClrUsed", wt.DWORD), ("biClrImportant", wt.DWORD)]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", wt.DWORD * 3)]


def grab(hwnd, rect: RECT):
    """Capture the window's own surface with PrintWindow, so an occluded game still yields its frame."""
    width, height = rect.right - rect.left, rect.bottom - rect.top
    window_dc = user32.GetWindowDC(hwnd)
    mem_dc = gdi32.CreateCompatibleDC(window_dc)
    bitmap = gdi32.CreateCompatibleBitmap(window_dc, width, height)
    gdi32.SelectObject(mem_dc, bitmap)

    ok = user32.PrintWindow(hwnd, mem_dc, PW_RENDERFULLCONTENT)
    if not ok:
        print("PrintWindow failed; falling back to BitBlt", file=sys.stderr)
        gdi32.BitBlt(mem_dc, 0, 0, width, height, window_dc, 0, 0, SRCCOPY)

    info = BITMAPINFO()
    info.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    info.bmiHeader.biWidth = width
    info.bmiHeader.biHeight = -height          # top-down
    info.bmiHeader.biPlanes = 1
    info.bmiHeader.biBitCount = 32
    info.bmiHeader.biCompression = 0

    buffer = ctypes.create_string_buffer(width * height * 4)
    gdi32.GetDIBits(mem_dc, bitmap, 0, height, buffer, ctypes.byref(info), 0)

    gdi32.DeleteObject(bitmap)
    gdi32.DeleteDC(mem_dc)
    user32.ReleaseDC(hwnd, window_dc)

    return Image.frombuffer("RGBA", (width, height), buffer.raw, "raw", "BGRA", 0, 1).convert("RGB")


def find_runs(image, min_length: int, dominant: str):
    """Long horizontal runs of bar-coloured pixels, one entry per row that has one."""
    width, height = image.size
    pixels = image.load()
    runs = []

    for y in range(height):
        start = None
        for x in range(width):
            r, g, b = pixels[x, y]
            red = r > 120 and r > g * 1.6 and r > b * 1.4
            green = g > 110 and g > r * 1.3 and g > b * 1.2
            hit = red if dominant == "red" else green
            if hit:
                if start is None:
                    start = x
            else:
                if start is not None and x - start >= min_length:
                    runs.append((y, start, x - 1, x - start))
                start = None
        if start is not None and width - start >= min_length:
            runs.append((y, start, width - 1, width - start))

    return runs


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--min-length", type=int, default=100)
    parser.add_argument("--dominant", choices=("red", "green"), default="red")
    parser.add_argument("--save", type=Path, help="save the captured frame for inspection")
    args = parser.parse_args()

    hwnd, rect = game_window()
    image = grab(hwnd, rect)
    print(f"window 0x{hwnd:X}  {image.size[0]}x{image.size[1]} at ({rect.left},{rect.top})", file=sys.stderr)

    if args.save:
        args.save.parent.mkdir(parents=True, exist_ok=True)
        image.save(args.save)
        print(f"saved {args.save}", file=sys.stderr)

    runs = find_runs(image, args.min_length, args.dominant)
    print(f"{len(runs)} {args.dominant} run(s) of >= {args.min_length}px")
    for y, x0, x1, length in runs[:25]:
        print(f"  y={y:4d}  x={x0:4d}..{x1:4d}  length={length:4d}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
