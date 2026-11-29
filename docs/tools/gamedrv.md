# `gamedrv` — scripted client driving, verified by machine oracles

## 1. Status

**In use** — 2026-11-29 (P519 build, P520 documentation). Code: [`tools/gamedrv/gamedrv.py`](../../tools/gamedrv/gamedrv.py);
coordinate map: [`tools/gamedrv/ui-map.json`](../../tools/gamedrv/ui-map.json); folder pointer:
[`tools/gamedrv/README.md`](../../tools/gamedrv/README.md).

Verified by execution on this machine:

| capability | measured |
|---|---|
| window lookup (pid, hwnd, rect, exe) | 0.14 s |
| full 1920×1080 `PrintWindow` capture | 0.33 s |
| tesseract OCR of one region | 0.2–0.5 s |
| DB assert against `Weapons.EquippedModIds` | 0.1 s |
| five-step sequence (2 clicks, shot, click, DB assert) | **4.1 s** |

The click path (SendInput) is exercised; `wait_for` was exercised live on 2026-11-29 — "Campaign" matched after 1.0 s, the
room gate "Fire Control" after 0.6 s, and a wrong screen aborted the run cleanly (`Ammo` timeout, exit 2) instead of
cascading. The **full Remove All cycle is not yet automated**, and the remaining failures are not yet attributed: the
later clicks (tab, back arrow) coincided with `GetForegroundWindow() == 0` — an inactive input desktop — so they may have
had no target at all. What is certain: the room reopened on the last selected doll (Basti's HG, not the Tololo weapon the
test targets) and the doll roster has no mapped selector, so the script's precondition is "the target weapon is already
open".

## 2. Why it exists

Driving the game through the agent's screenshot → vision-model → inference loop costs **15–40 s per action** before
retries: every observation is a separate model call and every action is a separate turn. A mis-click doubles it. That
priced a ten-minute regression test at ten minutes of wall clock and made multi-step UI verification impractical.

The concrete incidents this tool ends:

| incident | cost | what the tool does instead |
|---|---|---|
| P519: the agent posted clicks while the operator was navigating the same client | the sequence landed on an unrelated boss-challenge page; the "script" looked broken | one rule: never drive a client that has a human in it; the run owns the window |
| blind sequences cascade | one wrong coordinate walked lobby → challenge → wrong page | `wait_for` gates every screen transition |
| vision-model verification | 10–20 s per check, ambiguous ("four pips" too small to see) | DB, server log, OCR of body text, pixel diffs — 0.1–0.5 s, unambiguous |
| per-step turns | minutes per click | the whole sequence is one process, one tool call |

## 3. Interface

```text
python tools/gamedrv/gamedrv.py windows            # client window, pid, rect, exe path
python tools/gamedrv/gamedrv.py shot out.png       # PrintWindow capture (no focus steal)
python tools/gamedrv/gamedrv.py ocr x y w h        # OCR a 1920×1080 client region
python tools/gamedrv/gamedrv.py find "text"        # locate on-screen text: center + box, ready for click_xy
python tools/gamedrv/gamedrv.py play steps.json    # run a sequence
python tools/gamedrv/gamedrv.py play -             # sequence on stdin
```

`find` is the screen-mapping primitive: it prints `word  center=x,y  box=(x,y,w,h)` for every OCR hit, so a new
screen is mapped in one command instead of a screenshot round trip.

Steps (JSON array under `"steps"`):

| step | meaning |
|---|---|
| `{"click": "screen.element"}` | click a named point from `ui-map.json` |
| `{"click_xy": [x, y]}` | click absolute 1920×1080 client coordinates |
| `{"wait": 1200}` | milliseconds |
| `{"shot": "path.png"}` | capture to PNG |
| `{"ocr": [x, y, w, h]}` | OCR a region of the last capture (or a fresh one) |
| `{"wait_for": {"box": [x,y,w,h], "contains": "text", "timeout": 8000}}` | poll OCR until the screen is the expected one, or fail |
| `{"db": "2259"}` | print `Weapons.EquippedModIds` for a weapon row id |
| `{"db_modded": true}` | print every weapon row that wears at least one attachment (doll-agnostic oracle) |
| `{"assert_no_modded": true}` | fail unless no weapon wears any attachment |
| `{"assert_db": ["2259", "0,0,0,0"]}` | fail the run unless the slot list matches |
| `{"repeat": 2, "steps": [...]}` | repeat a block |
| `{"log": "..."}` | echo a marker |

Exit codes: `0` every step ran and every assert passed · `2` a wait/assert failed or no client was found.

## 4. Invariants

- **Never drive a client the operator is using.** Concurrent input is indistinguishable from a broken script; the run
  that produced P519's "boss challenge" failure was exactly this. Confirm the client is idle before `play`.
- **Every screen transition is gated** with `wait_for` before the next click. A sequence without gates is a sequence
  that can walk off the screen it thinks it is on.
- **Oracles are machine facts.** DB rows, server-log lines, OCR of body text and pixel diffs. The vision model is for
  **mapping a new screen once**, never for routine verification.
- **Read-only by default.** `shot`/`ocr`/`db` change nothing. Only `click`/`click_xy` act, and only on the game window
  that owns the foreground at that moment. Nothing writes into the client install.
- **The map is data.** Coordinates live in `ui-map.json`, per build and per resolution (1920×1080 baseline, scaled to
  the real window rect). A map entry is verified by a `wait_for`, not by trust.

## 5. Design decisions

| decision | rejected | why |
|---|---|---|
| SendInput with a real foreground (`AttachThreadInput` + `SetForegroundWindow`) | `PostMessage(WM_LBUTTONDOWN)` alone | PostMessage worked for some UI elements (weapon card, Remove All on the retail client) and silently did nothing on others (the Attachments tab). SendInput is what a human click is; the cost is that it needs the window in front, which the driver does itself |
| `PrintWindow(PW_RENDERFULLCONTENT)` | screen grab / BitBlt | captures the window without stealing focus or depending on z-order; verified against the game earlier (screen-capture work) |
| tesseract of one region | vision model per check | 0.2–0.5 s vs 10–20 s, and body text is reliable; stylised labels are not (see §7) |
| JSON steps in one process | one tool call per action | the whole point: one inference, one call, seconds |
| DB assert as the primary oracle | screenshot comparison | the DB is the server's truth; the UI is only the oracle when the UI is the question |
| 1920×1080 map + scaling | per-window pixel hunting | the client is fullscreen 1920×1080 here; scaling keeps one map usable if the window moves |

## 6. Test plan

The Remove All cycle, as a script (`tools/gamedrv/remove-all.json` — extend it with the gates before a live run):

1. `assert_db ["2259", "433,440,449,465"]` — the pre-state.
2. `click room.weapon_card` → `wait_for` the weapon page (body text `Ammo` / the weapon name).
3. `click weapon.attachments_tab` (twice; the first click can be consumed by the tab hover) → `wait_for` body text
   `Attachment Bonus` or `No attribute bonus`.
4. `click attachments.remove_all` → `assert_db ["2259", "0,0,0,0"]` (P519's reply empties all four).
5. `click attachments.back` → `wait_for` `Staging Area` → `ocr` the stat row; expect the never-modded percentage.
6. `shot` before/after and diff the weapon-card region against a zero-attachment reference (P519: 0 changed pixels).

Known answers from the manual P519 run: DB `{0,0,0,0}`, page "No attribute bonus", stat row 145 %, card region
pixel-identical, no `same key` / `HLCDNNPNAIA` in `Player.log`.

## 7. Open questions

- **OCR on stylised text.** Tab labels ("Weapons"/"Attachments"), the weapon name and small pips are unreliable; body
  text and menu items are fine. For icons, use pixel/template checks. A new screen is mapped once with a vision capture
  and then kept in `ui-map.json`.
- **Screen-transition timing.** 0.7–1.5 s covers the observed transitions; the gate absorbs the rest. A run against a
  slow/loading client should raise the `timeout`, not add sleeps.
- **Two clients share the exe name.** Steam's build and the standalone are both `GF2_Exilium.exe`; `find_window` takes
  the first match, so a run must ensure only the intended client is running (the same trap as the launcher watchdog,
  P478). `prefer_substr` exists in the API for the path filter.
- **The map is per-build.** Coordinates are the Darkwinter `3.0.5400` layout at 1920×1080; another build or resolution
  needs its own verification pass (one vision capture + one `wait_for` per screen).
- **The doll roster is unmapped.** The room opens on the last selected doll, and no reliable roster selector exists yet
  (portrait clicks were tried while the input desktop was inactive, so the negative result is unproven). Per-weapon page
  layouts may also differ (an HG page did not show Quick Equip / Remove All where the AR page does — unverified for the
  same reason). Until both are mapped with an active session, the Remove All script's precondition is "the target weapon
  is already open".

## 8. Links

- [`docs/audit/06-phases-241-332.md`](../audit/06-phases-241-332.md) — P519 (the retail capture that closed Remove All)
  and P520 (this tool, and the contention lesson).
- [`docs/refitting-room.md`](../refitting-room.md) §1.1a — the Remove All reply the test exercises.
- [`docs/tools/capture.md`](capture.md) / [`replay.md`](replay.md) — the protocol-side tools; `gamedrv` is the UI-side
  complement, and the server log/DB it asserts against are those tools' output.
- [`tools/captures/haoplay-3.0.5388-remove-all-261129.pcap`](../../tools/captures/README.md) — the retail exchange.
