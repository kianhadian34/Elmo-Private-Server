#!/usr/bin/env python
"""gamedrv — drive the GF2 client from one script: clicks, waits, screenshots, OCR, DB checks.

Why this exists: driving the game through a per-step screenshot + vision model costs 15-40 s per action and
fails whenever a click is delivered without focus. This runs the whole sequence in one process (a few seconds),
takes input through SendInput (real clicks, which this client accepts), and verifies with cheap oracles:
the server database, tesseract OCR of a region, and pixel diffs.

Usage:
    python tools/gamedrv/gamedrv.py windows
    python tools/gamedrv/gamedrv.py play steps.json
    python tools/gamedrv/gamedrv.py play -            # steps JSON on stdin
    python tools/gamedrv/gamedrv.py shot out.png
    python tools/gamedrv/gamedrv.py ocr 1250 320 205 80

Step types (JSON list, executed in order):
    {"click": "name"}              click a named point from ui-map.json
    {"click_xy": [x, y]}           click absolute screen pixels
    {"wait": 800}                  milliseconds
    {"shot": "path.png"}           PrintWindow capture -> PNG
    {"ocr": [x, y, w, h]}          OCR a screen region, print text
    {"db": "2259"}                 print Weapons.EquippedModIds for a weapon row id
    {"assert_db": ["2259", "0,0,0,0"]}   fail (exit 2) unless the slot list matches
    {"repeat": 2, "steps": [...]}  repeat a nested block
    {"log": "message"}             echo a marker

Named points live in tools/gamedrv/ui-map.json, keyed by screen, in 1920x1080 client coordinates.
"""
from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import csv
import json
import os
import subprocess
import sys
import time
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
MAP_PATH = Path(__file__).with_name("ui-map.json")
PSQL = r"C:\Program Files\PostgreSQL\16\bin\psql.exe"
TESSERACT = r"C:\Program Files\Tesseract-OCR\tesseract.exe"
GAME_EXE_SUFFIX = "GF2_Exilium.exe"

user32 = ctypes.WinDLL("user32", use_last_error=True)
gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

PROCESS_QUERY_LIMITED_INFORMATION = 0x1000


def pid_path(pid: int) -> str:
    h = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not h:
        return ""
    buf = ctypes.create_unicode_buffer(1024)
    size = wt.DWORD(1024)
    ok = kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size))
    kernel32.CloseHandle(h)
    return buf.value if ok else ""

MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_MOVE = 0x0001
MOUSEEVENTF_ABSOLUTE = 0x8000


class RECT(ctypes.Structure):
    _fields_ = [("left", wt.LONG), ("top", wt.LONG), ("right", wt.LONG), ("bottom", wt.LONG)]


class POINT(ctypes.Structure):
    _fields_ = [("x", wt.LONG), ("y", wt.LONG)]


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wt.LONG), ("dy", wt.LONG), ("mouseData", wt.DWORD),
                ("dwFlags", wt.DWORD), ("time", wt.DWORD), ("dwExtraInfo", ctypes.POINTER(wt.ULONG))]


class INPUT(ctypes.Structure):
    class _U(ctypes.Union):
        _fields_ = [("mi", MOUSEINPUT)]
    _anonymous_ = ("u",)
    _fields_ = [("type", wt.DWORD), ("u", _U)]


def find_window(exe_suffix: str = GAME_EXE_SUFFIX, prefer_substr: str | None = None):
    """Return (hwnd, pid, path) of the first top-level window owned by a process whose exe matches."""
    found = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def _enum(hwnd, _lparam):
        if not user32.IsWindowVisible(hwnd):
            return True
        length = user32.GetWindowTextLengthW(hwnd)
        if length == 0:
            return True
        pid = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        exe = pid_path(pid.value)
        if not exe.lower().endswith(exe_suffix.lower()):
            return True
        if prefer_substr and prefer_substr.lower() not in exe.lower():
            return True
        title = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, title, length + 1)
        found.append((hwnd, pid.value, exe, title.value))
        return True

    user32.EnumWindows(_enum, 0)
    return found[0] if found else None


def window_rect(hwnd):
    r = RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r.left, r.top, r.right - r.left, r.bottom - r.top


def focus(hwnd):
    """Foreground the game even when SetForegroundWindow is refused (AttachThreadInput trick)."""
    fg = user32.GetForegroundWindow()
    if fg == hwnd:
        return True
    target_thread = user32.GetWindowThreadProcessId(hwnd, None)
    this_thread = ctypes.windll.kernel32.GetCurrentThreadId()
    attached = user32.AttachThreadInput(this_thread, target_thread, True)
    user32.ShowWindow(hwnd, 9)  # SW_RESTORE
    user32.BringWindowToTop(hwnd)
    ok = user32.SetForegroundWindow(hwnd)
    user32.SetFocus(hwnd)
    if attached:
        user32.AttachThreadInput(this_thread, target_thread, False)
    time.sleep(0.05)
    return bool(ok) or user32.GetForegroundWindow() == hwnd


def click(x: int, y: int, hwnd, double: bool = False):
    """Absolute SendInput click at screen pixels, after making sure the window owns the foreground."""
    focus(hwnd)
    sw = user32.GetSystemMetrics(0)
    sh = user32.GetSystemMetrics(1)
    ax = int(x * 65535 / (sw - 1))
    ay = int(y * 65535 / (sh - 1))

    def send(flags, dx=ax, dy=ay):
        inp = INPUT(type=0, u=INPUT._U(mi=MOUSEINPUT(dx, dy, 0, flags, 0, None)))
        user32.SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))

    send(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE)
    time.sleep(0.03)
    send(MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_ABSOLUTE)
    time.sleep(0.05)
    send(MOUSEEVENTF_LEFTUP | MOUSEEVENTF_ABSOLUTE)
    if double:
        time.sleep(0.08)
        send(MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_ABSOLUTE)
        time.sleep(0.05)
        send(MOUSEEVENTF_LEFTUP | MOUSEEVENTF_ABSOLUTE)


def capture(hwnd, path: str | None = None) -> Image.Image:
    """PrintWindow(PW_RENDERFULLCONTENT) capture of the client area."""
    left, top, width, height = window_rect(hwnd)
    hwnd_dc = user32.GetWindowDC(hwnd)
    mfc_dc = gdi32.CreateCompatibleDC(hwnd_dc)
    bmp = gdi32.CreateCompatibleBitmap(hwnd_dc, width, height)
    gdi32.SelectObject(mfc_dc, bmp)
    ok = user32.PrintWindow(hwnd, mfc_dc, 2)  # PW_RENDERFULLCONTENT

    class BITMAPINFOHEADER(ctypes.Structure):
        _fields_ = [("biSize", wt.DWORD), ("biWidth", wt.LONG), ("biHeight", wt.LONG),
                    ("biPlanes", wt.WORD), ("biBitCount", wt.WORD), ("biCompression", wt.DWORD),
                    ("biSizeImage", wt.DWORD), ("biXPelsPerMeter", wt.LONG), ("biYPelsPerMeter", wt.LONG),
                    ("biClrUsed", wt.DWORD), ("biClrImportant", wt.DWORD)]

    bi = BITMAPINFOHEADER()
    bi.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bi.biWidth = width
    bi.biHeight = -height
    bi.biPlanes = 1
    bi.biBitCount = 32
    bi.biCompression = 0
    buf = ctypes.create_string_buffer(width * height * 4)
    gdi32.GetDIBits(mfc_dc, bmp, 0, height, buf, ctypes.byref(bi), 0)
    gdi32.DeleteObject(bmp)
    gdi32.DeleteDC(mfc_dc)
    user32.ReleaseDC(hwnd, hwnd_dc)
    img = Image.frombuffer("RGBA", (width, height), buf, "raw", "BGRA", 0, 1).convert("RGB")
    if path:
        Path(path).parent.mkdir(parents=True, exist_ok=True)
        img.save(path)
    return img


def ocr(img: Image.Image, box) -> str:
    x, y, w, h = box
    tmp = Path(os.environ.get("TMPDIR", ".")) / "gamedrv_ocr.png"
    img.crop((x, y, x + w, y + h)).resize((w * 4, h * 4)).save(tmp)
    out = subprocess.run([TESSERACT, str(tmp), "stdout", "--psm", "6"],
                         capture_output=True, text=True, encoding="utf-8", errors="replace")
    return " ".join(out.stdout.split())


def ocr_words(img: Image.Image, box=None):
    """Yield (word, left, top, width, height) for the whole image or one region, via tesseract TSV."""
    if box:
        x, y, w, h = box
        img = img.crop((x, y, x + w, y + h)).resize((w * 3, h * 3))
    tmp = Path(os.environ.get("TMPDIR", ".")) / "gamedrv_words.png"
    img.save(tmp)
    out = subprocess.run([TESSERACT, str(tmp), "stdout", "--psm", "11", "tsv"],
                         capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
    scale = 3 if box else 1
    for row in csv.DictReader(out.splitlines(), delimiter="\t"):
        word = (row.get("text") or "").strip()
        if not word:
            continue
        try:
            left = int(row["left"]) // scale
            top = int(row["top"]) // scale
            width = int(row["width"]) // scale
            height = int(row["height"]) // scale
        except (KeyError, ValueError):
            continue
        if box:
            left += box[0]
            top += box[1]
        yield word, left, top, width, height


def db_slots(weapon_id: str) -> str:
    env = dict(os.environ, PGPASSWORD="password")
    out = subprocess.run(
        [PSQL, "-U", "postgres", "-h", "127.0.0.1", "-d", "elmosimulator", "-t", "-A", "-c",
         f'SELECT "EquippedModIds" FROM "Weapons" WHERE "Id"={int(weapon_id)};'],
        capture_output=True, text=True, env=env)
    return out.stdout.strip().replace("{", "").replace("}", "")


def db_modded() -> list[str]:
    """Weapon row ids that currently wear at least one attachment — a doll-agnostic oracle."""
    env = dict(os.environ, PGPASSWORD="password")
    sql = ('SELECT "Id" FROM "Weapons" '
           'WHERE EXISTS (SELECT 1 FROM unnest("EquippedModIds") AS v WHERE v <> 0) '
           'ORDER BY "Id";')
    out = subprocess.run(
        [PSQL, "-U", "postgres", "-h", "127.0.0.1", "-d", "elmosimulator", "-t", "-A", "-c", sql],
        capture_output=True, text=True, env=env)
    return [line.strip() for line in out.stdout.splitlines() if line.strip()]


def load_map() -> dict:
    return json.loads(MAP_PATH.read_text(encoding="utf-8"))


def _resolve_point(name: str, ui: dict, rect) -> tuple[int, int]:
    screen, _, element = name.partition(".")
    pts = ui.get(screen, {})
    if element not in pts:
        raise KeyError(f"unknown ui-map point '{name}' (screen '{screen}', element '{element}')")
    # ui-map stores 1920x1080 client coordinates; scale to the real window rect
    bx, by = pts[element]
    left, top, width, height = rect
    return int(left + bx * width / 1920), int(top + by * height / 1080)


def run_steps(steps, hwnd, rect, ui):
    last_img = None
    for step in steps:
        if "repeat" in step:
            for _ in range(int(step["repeat"])):
                run_steps(step["steps"], hwnd, rect, ui)
            continue
        if "click" in step:
            x, y = _resolve_point(step["click"], ui, rect)
            click(x, y, hwnd)
            print(f"click {step['click']} -> {x},{y}")
        elif "click_xy" in step:
            x, y = step["click_xy"]
            left, top, width, height = rect
            click(int(left + x * width / 1920), int(top + y * height / 1080), hwnd)
            print(f"click_xy {x},{y}")
        elif "wait" in step:
            time.sleep(float(step["wait"]) / 1000.0)
        elif "shot" in step:
            last_img = capture(hwnd, step["shot"])
            print(f"shot {step['shot']}")
        elif "wait_for" in step:
            spec = step["wait_for"]
            box = spec["box"]
            needle = spec["contains"].lower()
            timeout = float(spec.get("timeout", 8000)) / 1000.0
            started = time.time()
            while True:
                text = ocr(capture(hwnd), box).lower()
                if needle in text:
                    print(f"wait_for '{spec['contains']}' OK after {time.time() - started:.1f}s")
                    break
                if time.time() - started > timeout:
                    print(f"WAIT_FOR TIMEOUT '{spec['contains']}' — last text: {text!r}")
                    return 2
                time.sleep(0.4)
        elif "ocr" in step:
            img = last_img or capture(hwnd)
            print(f"ocr {step['ocr']}: {ocr(img, step['ocr'])}")
        elif "db" in step:
            print(f"db weapon {step['db']}: [{db_slots(str(step['db']))}]")
        elif "db_modded" in step:
            print(f"db modded weapons: {db_modded()}")
        elif "assert_no_modded" in step:
            modded = db_modded()
            if modded:
                print(f"ASSERT_NO_MODDED FAIL: still wearing attachments -> {modded}")
                return 2
            print("assert_no_modded: none OK")
        elif "assert_db" in step:
            wid, want = step["assert_db"]
            got = db_slots(str(wid))
            if got.replace(" ", "") != want.replace(" ", ""):
                print(f"ASSERT_DB FAIL weapon {wid}: want [{want}] got [{got}]")
                return 2
            print(f"assert_db weapon {wid}: [{got}] OK")
        elif "log" in step:
            print(f"-- {step['log']}")
        else:
            print(f"unknown step: {step}", file=sys.stderr)
            return 2
    return 0


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2
    cmd = argv[1]
    if cmd == "windows":
        hit = find_window()
        if hit:
            hwnd, pid, exe, title = hit
            print(f"hwnd={hwnd} pid={pid} title={title!r} exe={exe} rect={window_rect(hwnd)}")
        return 0

    hit = find_window()
    if not hit:
        print("no GF2 client window found", file=sys.stderr)
        return 2
    hwnd, pid, exe, title = hit
    rect = window_rect(hwnd)
    ui = load_map()

    if cmd == "shot":
        capture(hwnd, argv[2] if len(argv) > 2 else None)
        print(f"shot {argv[2] if len(argv) > 2 else '(memory)'}")
        return 0
    if cmd == "ocr":
        img = capture(hwnd)
        print(ocr(img, [int(v) for v in argv[2:6]]))
        return 0
    if cmd == "find":
        needle = argv[2].lower()
        img = capture(hwnd)
        hits = [row for row in ocr_words(img) if needle in row[0].lower()]
        for word, left, top, width, height in hits:
            print(f"{word}\tcenter={left + width // 2},{top + height // 2}\tbox=({left},{top},{width},{height})")
        print(f"# {len(hits)} hit(s)")
        return 0 if hits else 1
    if cmd == "play":
        raw = sys.stdin.read() if argv[2] == "-" else Path(argv[2]).read_text(encoding="utf-8")
        return run_steps(json.loads(raw)["steps"], hwnd, rect, ui)
    print(f"unknown command {cmd}", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
