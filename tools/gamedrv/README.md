# `tools/gamedrv/` — drive the GF2 client without the vision loop

**Status:** in use (P519). One script runs a whole click sequence and verifies it with machine oracles.

```text
python tools/gamedrv/gamedrv.py windows          # find the client window + rect
python tools/gamedrv/gamedrv.py shot out.png     # PrintWindow capture (0.3 s)
python tools/gamedrv/gamedrv.py ocr x y w h      # OCR one region
python tools/gamedrv/gamedrv.py find "text"      # locate on-screen text -> center + box for click_xy
python tools/gamedrv/gamedrv.py play steps.json  # run a sequence
```

Step types: `click <name>` (from `ui-map.json`), `click_xy [x,y]`, `wait <ms>`, `shot <path>`,
`ocr [x,y,w,h]`, `wait_for {box, contains, timeout}`, `db <weaponId>`, `db_modded`, `assert_no_modded`,
`assert_db [id, "a,b,c,d"]`, `repeat`, `log`. Exit `2` on a failed wait/assert.

## Why it exists — the measured cost of the obvious way

Playing through the agent's screenshot → vision-model → inference loop costs **15–40 s per action** before any retry,
because every observation is a separate model call and every action is a separate turn. Measured in this session:

| path | time |
|---|---|
| window lookup | **0.14 s** |
| full 1920×1080 PrintWindow capture | **0.33 s** |
| tesseract OCR of one region | **0.2–0.5 s** |
| `assert_db` round-trip | **0.1 s** |
| a five-step scripted sequence (2 clicks, 1 shot, 1 click, 1 DB assert) | **4.1 s** |
| the same steps through the vision loop | minutes |

The driver is not clever: it batches what the loop did one step at a time, and it checks results with things that are
cheap and unambiguous — the server database, OCR of one region, pixel diffs — instead of asking a vision model what is
on screen.

## Rules that keep it honest

- **Never drive the client while the operator is in it.** Concurrent input is the one failure that looks exactly like a
  broken script (P519 hit it: a posted click sequence landed on a boss-challenge screen because a human was navigating).
  Check with the operator, or take the window for the run.
- **Gate every navigation.** After a click that should change screen, `wait_for` a word unique to the new screen before
  the next click; a blind sequence cascades a single mis-click into an unrelated page.
- **Prefer the server as the oracle.** `assert_db` beats a screenshot for anything the DB models; the server log beats
  both for "did the handler answer".
- **OCR is unreliable on stylised game text** (tab labels, glow). Use it on body text ("No attribute bonus",
  "Staging Area", step names), and pixel/template checks for icons. Mapping a new screen is a one-time job — do it with
  one vision capture, then keep the coordinates in `ui-map.json`.

## Coordinates

`ui-map.json` holds named points in 1920×1080 client space; the driver scales them to the real window rect. Screens:
`campaign` (lobby), `room` (doll overview), `weapon` (weapon page), `attachments` (attachment page).
