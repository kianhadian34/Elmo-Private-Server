#!/usr/bin/env python3
"""Read-only memory probe: find a 32-bit value in the standalone client, then watch it.

This is the M1 spike (docs/MakiDamageMeter/06-roadmap.md). It never writes to the game: every handle it opens is
`PROCESS_VM_READ | PROCESS_QUERY_INFORMATION`, and there is no code path that writes memory.

Process selection is by **path**, never by image name — Steam retail and our standalone are both
`GF2_Exilium.exe` (the same trap as `docs/handoff-combat-and-deployment.md` §6). The default only accepts the
standalone build; retail requires the explicit `--allow-retail` flag, which exists so the probe can be pointed at
it deliberately and never by accident.

Usage:
    # where does 4701 live?
    python MakiDamageMeter/probes/scan_hp.py scan --value 4701

    # poll those addresses and print every change, 10 Hz
    python MakiDamageMeter/probes/scan_hp.py watch --value 4701 --seconds 60

    # add a second value and show a hex window around the first hit
    python MakiDamageMeter/probes/scan_hp.py scan --value 4701 --value 12000 --context 64
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import struct
import sys
import time
from dataclasses import dataclass

PROCESS_QUERY_INFORMATION = 0x0400
PROCESS_VM_READ = 0x0010

MEM_COMMIT = 0x1000
MEM_PRIVATE = 0x20000
MEM_MAPPED = 0x40000
MEM_IMAGE = 0x1000000

PAGE_READWRITE = 0x04
PAGE_WRITECOPY = 0x08
PAGE_EXECUTE_READWRITE = 0x40
PAGE_EXECUTE_WRITECOPY = 0x80
PAGE_GUARD = 0x100
PAGE_NOACCESS = 0x01

READABLE = (PAGE_READWRITE, PAGE_WRITECOPY, PAGE_EXECUTE_READWRITE, PAGE_EXECUTE_WRITECOPY)
CHUNK = 4 * 1024 * 1024

kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)


class MEMORY_BASIC_INFORMATION64(ctypes.Structure):
    _fields_ = [
        ("BaseAddress", ctypes.c_ulonglong),
        ("AllocationBase", ctypes.c_ulonglong),
        ("AllocationProtect", wt.DWORD),
        ("__alignment1", wt.DWORD),
        ("RegionSize", ctypes.c_ulonglong),
        ("State", wt.DWORD),
        ("Protect", wt.DWORD),
        ("Type", wt.DWORD),
        ("__alignment2", wt.DWORD),
    ]


kernel32.OpenProcess.restype = wt.HANDLE
kernel32.VirtualQueryEx.restype = ctypes.c_size_t
kernel32.ReadProcessMemory.restype = wt.BOOL


@dataclass
class Region:
    base: int
    size: int
    typ: int
    protect: int


def find_standalone_pid(path_marker: str, allow_retail: bool) -> int:
    import psutil

    candidates = []
    for proc in psutil.process_iter(["pid", "name", "exe"]):
        try:
            if (proc.info["name"] or "").lower() != "gf2_exilium.exe":
                continue
            exe = proc.info["exe"] or ""
            candidates.append((proc.info["pid"], exe))
        except (psutil.NoSuchProcess, psutil.AccessDenied):
            continue

    if not candidates:
        raise SystemExit("no GF2_Exilium.exe running")

    standalone = [(p, e) for p, e in candidates if path_marker.lower() in e.lower()]
    if standalone:
        return standalone[0][0]

    if allow_retail:
        print(f"WARNING: falling back to a non-standalone client (retail): {candidates[0]}", file=sys.stderr)
        return candidates[0][0]

    listing = "\n".join(f"  pid {p}  {e}" for p, e in candidates)
    raise SystemExit(
        f"no process whose path contains {path_marker!r}; refusing to touch the others:\n{listing}\n"
        f"pass --allow-retail to deliberately probe one of them"
    )


def open_readonly(pid: int) -> wt.HANDLE:
    handle = kernel32.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, False, pid)
    if not handle:
        raise SystemExit(f"OpenProcess failed (error {ctypes.get_last_error()}) — try running elevated")
    return handle


def regions(handle: wt.HANDLE) -> list[Region]:
    out: list[Region] = []
    address = 0
    mbi = MEMORY_BASIC_INFORMATION64()
    while kernel32.VirtualQueryEx(handle, ctypes.c_void_p(address), ctypes.byref(mbi), ctypes.sizeof(mbi)):
        if mbi.State == MEM_COMMIT and mbi.Protect in READABLE and not mbi.Protect & PAGE_GUARD:
            out.append(Region(mbi.BaseAddress, mbi.RegionSize, mbi.Type, mbi.Protect))
        address = mbi.BaseAddress + mbi.RegionSize
        if address > 0x7FFFFFFF0000:
            break
    return out


def read(handle: wt.HANDLE, address: int, size: int) -> bytes | None:
    buf = ctypes.create_string_buffer(size)
    got = ctypes.c_size_t(0)
    ok = kernel32.ReadProcessMemory(handle, ctypes.c_void_p(address), buf, size, ctypes.byref(got))
    if not ok:
        return None
    return buf.raw[: got.value]


def scan(handle: wt.HANDLE, value: int, limit_per_value: int = 400) -> list[int]:
    pattern = struct.pack("<i", value & 0xFFFFFFFF if value < 2**31 else value - 2**32)
    hits: list[int] = []
    total_bytes = 0
    for region in regions(handle):
        offset = 0
        while offset < region.size and len(hits) < limit_per_value:
            size = min(CHUNK, region.size - offset)
            data = read(handle, region.base + offset, size)
            if data:
                total_bytes += len(data)
                pos = data.find(pattern)
                while pos >= 0:
                    hits.append(region.base + offset + pos)
                    if len(hits) >= limit_per_value:
                        break
                    pos = data.find(pattern, pos + 4)
            offset += size
    print(f"scanned {total_bytes / (1024**2):.0f} MB, {len(hits)} hit(s) for {value}", file=sys.stderr)
    return hits


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="cmd", required=True)

    for name in ("scan", "watch"):
        p = sub.add_parser(name)
        p.add_argument("--value", type=int, action="append", required=True, help="int32 to look for (repeatable)")
        p.add_argument("--path-marker", default="Exilium Standalone Global",
                       help="substring of the client path that identifies OUR build")
        p.add_argument("--allow-retail", action="store_true")
        if name == "scan":
            p.add_argument("--context", type=int, default=0, help="hex dump this many bytes around each first hit")
        else:
            p.add_argument("--seconds", type=float, default=60)
            p.add_argument("--hz", type=float, default=10)
            p.add_argument("--address", type=lambda s: int(s, 0), action="append", default=None,
                           help="watch this address instead of scanning (repeatable)")

    args = parser.parse_args()
    pid = find_standalone_pid(args.path_marker, args.allow_retail)
    handle = open_readonly(pid)
    print(f"attached to pid {pid} (read-only)", file=sys.stderr)

    if args.cmd == "scan":
        found: dict[int, list[int]] = {}
        for value in args.value:
            hits = scan(handle, value)
            found[value] = hits
            print(f"== {value}: {len(hits)} hit(s)")
            for addr in hits[:12]:
                print(f"   0x{addr:012X}")
            if args.context and hits:
                window = read(handle, hits[0] - args.context, args.context * 2 + 4) or b""
                print(f"   context @0x{hits[0]:012X}: {window.hex(' ')}")
        return 0

    addresses = list(args.address) if args.address else []
    if not addresses:
        for value in args.value:
            addresses.extend(scan(handle, value)[:8])

    if not addresses:
        print("nothing to watch", file=sys.stderr)
        return 1

    print(f"watching {len(addresses)} address(es) for {args.seconds}s", file=sys.stderr)
    baseline: dict[int, int | None] = {}
    deadline = time.time() + args.seconds
    interval = 1.0 / max(1.0, args.hz)
    while time.time() < deadline:
        for addr in addresses:
            raw = read(handle, addr, 4)
            value = struct.unpack("<i", raw)[0] if raw else None
            if value != baseline.get(addr, object()):
                if addr in baseline:
                    print(f"{time.time():.3f}  0x{addr:012X}  {baseline[addr]} -> {value}")
                baseline[addr] = value
        time.sleep(interval)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
