#!/usr/bin/env python3
"""Window capture for the standalone client (PrintWindow, read-only).

Shared by the probes and the bar sampler. The standalone client is selected **by process path**, because Steam retail
and our build are both `GF2_Exilium.exe`, and the frame is captured with `PrintWindow(PW_RENDERFULLCONTENT)` so an
occluded game still yields its own surface instead of whatever is on top of it.
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import sys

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


