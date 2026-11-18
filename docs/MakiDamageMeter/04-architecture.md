# 04 — Architecture

## Components

```
┌────────────────────────┐        ┌──────────────────────────┐
│ context logger         │        │ collector                │
│ (server side, ours)    │        │ (client side, read-only) │
│ · f22 per doll         │        │ · unit array / HP field  │
│ · f11 / f12 skills     │        │ · damage events          │
│ · stage + enemies      │        │ · actor (turn)           │
│ · RandomSeed           │        │                          │
└───────────┬────────────┘        └────────────┬─────────────┘
            │ battle.jsonl                     │ hit.jsonl
            └──────────────┬───────────────────┘
                           ▼
                 ┌───────────────────┐      ┌────────────────────┐
                 │ joiner            │─────▶│ calibration report │
                 │ battle × hit      │      │ predicted vs actual │
                 └─────────┬─────────┘      └────────────────────┘
                           │ dataset.jsonl
                           ▼
                 ┌───────────────────┐
                 │ consumer          │
                 │ DPS simulator     │  (read-only: exports only)
                 └───────────────────┘
```

The **overlay** (bars per doll, DPS, share) is a view onto the same event stream, not part of the data path.
It is built last because it consumes the pipeline; it does not feed it.

## The collector, three modes

| mode | where it runs | what it reads | fidelity |
|---|---|---|---|
| **lab-inject** | inside the game process (our standalone only) | unit array located by value anchor (the server's `f22` HP values), or a page-guard breakpoint on the HP field for per-hit events | exact, per hit |
| **retail-external** | separate process, `ReadProcessMemory` | the UI's `cur/max` HP string and the turn panel, found by pattern scan — no fixed offsets | ≈10 Hz, damage = ΔHP |
| **retail-screen** | separate process, `PrintWindow` + OCR | the same two fields as pixels | 2–5 Hz, estimated |

All three emit the same `hit` records with a different `source`/`confidence`. The calibration layer weights them
accordingly, so a screen-derived sample can support a range while a hooked sample can pin an exact coefficient.

## Hard invariants

1. **Read-only on the game process.** No writes, no remote thread creation in retail mode, no memory patching.
   The lab collector may *read* and may *hook* only inside our own client, where the server is also ours.
2. **The simulator project is never modified.** It is a consumer of exported datasets.
3. **No fabricated rows.** A hit whose HP delta does not match its damage is dropped and the battle is marked
   incomplete.

## The calibration loop (the actual product)

For one ability, in a controlled fight:

1. Deploy a doll whose exact `f22` we logged, into a stage with a known target.
2. Record the hits (and the seed).
3. Compute `observed = damage / (ATK × product_of_known_modifiers)`.
4. Compare with the catalogue's `candidate_multiplier_pct` (currently `BattleEffectData.f20`).
5. If they agree across several stat configurations → the field is confirmed and the ability is "learned".
6. If they disagree → the difference is a hidden term (condition, element, defence formula); the paired-seed
   difference isolates it.

Step 5 and 6 are the reason the seed matters: with the same seed, crits are held constant, so a stat change
produces a clean ratio rather than a statistical average.

## Patch resilience

Every client patch can move IL2CPP structures. The design absorbs that:

- **Anchor on values and rendered text, not offsets.** The lab anchor is "a cluster of HP values we computed";
  the retail anchor is "a `cur/max` string in memory". Neither is a hard-coded address.
- **Per-build profile, like `goon/rvas.rs`.** Image size + verified signatures; an unknown build means the
  collector refuses to attach rather than reading garbage.
- **Fail closed.** If the anchor does not resolve, the tool reports "not attached"; it never guesses.
