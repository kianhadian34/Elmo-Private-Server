#!/usr/bin/env python3
"""One-command status: is the watcher running, and what has it collected?

Usage:
    python MakiDamageMeter/src/status.py
"""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATASET = ROOT / "data" / "samples.jsonl"
LOG = ROOT / "data" / "autowatch.log"


def watcher_processes() -> list[int]:
    script = ("Get-CimInstance Win32_Process -Filter \"Name='python.exe'\" | "
              "Where-Object { $_.CommandLine -like '*autowatch*' } | Select-Object -ExpandProperty ProcessId")
    try:
        out = subprocess.run(["powershell", "-NoProfile", "-Command", script],
                             capture_output=True, text=True, timeout=60).stdout
    except Exception:
        return []
    return [int(line) for line in out.split() if line.strip().isdigit()]


def main() -> int:
    pids = watcher_processes()
    running = len(pids) > 0
    print(f"watcher      {'RUNNING' if running else 'STOPPED'}"
          + (f"  (pid {', '.join(str(p) for p in pids)})" if pids else ""))

    if LOG.exists():
        tail = [l for l in LOG.read_text(encoding="utf-8").splitlines() if l.strip()][-1:]
        print(f"last event   {tail[0] if tail else '(none)'}")

    if not DATASET.exists():
        print("dataset      (none yet)")
        return 0

    rows = [json.loads(l) for l in DATASET.read_text(encoding="utf-8").splitlines() if l.strip()]
    complete = [r for r in rows if r.get("complete")]
    print(f"battles      {len(rows)} recorded, {len(complete)} complete, {len(rows) - len(complete)} partial")
    print()

    print(f"{'when':<17}{'battle':<16}{'units':>6}{'complete':>10}{'dealt':>10}  units")
    for r in rows:
        when = str(r.get("captured_at", ""))[5:16].replace("T", " ")
        names = ", ".join(u["name"] for u in r.get("units") or [])
        print(f"{when:<17}{r['battle_id']:<16}{r.get('units_captured', 0):>6}"
              f"{('yes' if r.get('complete') else 'PARTIAL'):>10}{r.get('damage_dealt_total', 0):>10}  {names}")

    total_dealt = sum(r.get("damage_dealt_total") or 0 for r in rows)
    print(f"\ntotal damage recorded across battles: {total_dealt:,}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
