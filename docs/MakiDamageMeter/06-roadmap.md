# 06 — Roadmap

Each milestone is a deliverable with an acceptance test, not a work area. Nothing starts before its predecessor
produces its acceptance evidence — the point of this project is that claims are checked.

## M1 — one battle, one dataset (lab)  ·  *outcome source settled: the client's Damage Stats screen, archived per battle*

**Build.** A read-only in-process collector on our standalone client that locates the battle's unit array by HP
anchor and emits `hit` records; the server-side context logger emits the matching `battle` record with `f22`,
skills, stage and seed.

**Acceptance.**
- one JSONL file per battle, hits joined to the lineup;
- `Σ damage` over one target reconciles with its starting HP plus overkill (or the battle is flagged incomplete);
- at least one fight where every hit is attributed to a doll that exists in `battle.lineup`.

**Kills the risk.** Proves the anchor technique works at all — if it does not, everything downstream changes.

## M2 — the catalogue  ·  *prototype delivered (`src/catalogue.py`)*

**Build.** Export every `BattleSkillData` row with its `f10` effects, the candidate multiplier (`f20`), and the
English tooltip; write `ability` records and a human-readable dossier per doll.

**Acceptance.**
- one `ability` record per skill variant, no row silently dropped;
- tooltip text present for ≥95 % of records (the rest listed by id, not blanked);
- the dossier for one doll read end-to-end by a human and judged *useful* — that is the whole point of the layer.

## M3 — calibration  ·  *scope reduced (2026-11-18): record measured values, do not derive formulas*

**Build.** The joiner plus a report of **measured** values: for each ability sampled, `damage ÷ (ATK × known modifiers)`
versus the catalogue's candidate multiplier, across at least two stat configurations.

**Acceptance.**
- `f20` confirmed or refuted on **three** abilities (settles open question 1);
- the seed-pairing test run: same seed, same actions, identical crit pattern (settles open question 2);
- a written verdict per ability: `confirmed`, `differs by <term>` or `unknown`.

## M4 — retail feed (optional)

**Build.** The external reader (memory or screen, per the operator's risk choice), emitting the same `hit`
records with lower `confidence`.

**Acceptance.** a retail fight's totals reconcile with the screen's own numbers, and no write to the game process
occurred (verified by construction: the tool has no write path).

## M5 — regression across patches

**Build.** Replay stored battles against the simulator after a patch and print predicted-versus-measured per
ability.

**Acceptance.** a one-page report that tells the operator, per ability, whether a patch changed it — which is the
difference between maintaining a simulator and re-auditing it by hand.

---

## Order and why

M1 before M2: the collector is the only piece with genuine technical risk (no names, encrypted metadata), while
the catalogue is mechanical. Proving the risky piece first prevents building a beautiful catalogue for a pipeline
that cannot observe anything.

M3 before M4: coefficients must be established where we have an oracle. Doing retail first means calibrating
against a source with no ground truth for stats.
