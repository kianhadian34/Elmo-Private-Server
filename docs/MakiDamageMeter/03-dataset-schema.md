# 03 — Dataset schema

Three record types, one JSON object per line (JSONL), each with a `kind` discriminator. Everything is additive:
a consumer ignores fields it does not know, and every record carries `schema` so a format change is visible.

## `battle` — the input side

Emitted by the server-side context logger at and around deploy.

```json
{
  "schema": 1,
  "kind": "battle",
  "battle_id": "b_20261117_194755_80921",
  "captured_at": "2026-11-17T19:47:55+03:30",
  "stage_id": 80921,
  "seed": 823741928374,
  "lineup": [
    {
      "gun_id": 1027,
      "slot": 3,
      "level": 60,
      "gun_class": 4,
      "duty": "Sentinel",
      "stats": { "atk": 2406, "hp": 4701, "def": 1374,
                 "atk_pct": 465, "hp_pct": 265, "def_pct": 170,
                 "crit": 300, "crit_dmg": 1295, "boost": 465 },
      "breakdown": { "helix": 0, "love": 105, "pattern": 245, "weapon": 49,
                     "attach": 0, "dispatch": 231 },
      "skills": [40030013, 40032022, 40031101, 40010020, 40020040],
      "key_rings": { "fixed": [10270905, 10270902, 10270903],
                     "expansion": [10270908, 10270908],
                     "common": [10270907] },
      "weapon": { "stc_id": 5110441, "break": 3, "mods": [ /* instances */ ] }
    }
  ],
  "enemies": [ { "unit_id": 1, "stc_id": 0, "hp": 12000, "def": 900, "element": "burn" } ]
}
```

Rules:

- `stats` are the server's `f22` values verbatim, in their wire scaling (`crit 300` = 30.0 %, `atk_pct 465`
  = 46.5 %). Never normalise in the record; normalise in the consumer.
- `enemies` is **[INFERRED]** from stage tables until a stage's enemy block is read from the client; mark rows
  `"enemies_source": "stage_table" | "observed"`.
- `seed` is mandatory. Without it a row cannot be paired with another run.

## `hit` — the outcome side

One record per damage event, as observed.

```json
{
  "schema": 1,
  "kind": "hit",
  "battle_id": "b_20261117_194755_80921",
  "seq": 17,
  "t_ms": 42113,
  "actor_id": 1027,
  "skill_id": 10270905,
  "target": { "unit_id": 1, "hp_before": 12000, "hp_after": 9763 },
  "damage": 2237,
  "crit": true,
  "buffs_active": ["40010020"],
  "source": "lab",
  "confidence": "exact"
}
```

Rules and invariants — a row that violates one is dropped, not repaired:

1. `damage == hp_before - hp_after` for the **polling** sources; for the page-guard source `damage` is the
   event value and the HP delta must match within overkill.
2. `hp_after >= 0`; overkill is recorded as `overkill = damage - hp_before` rather than a negative HP.
3. `actor_id` must be a member of `battle.lineup` — this is the join that makes attribution checkable.
4. `confidence`: `exact` (in-process hook), `delta` (HP polling), `estimated` (OCR). Consumers weight by this.

## `ability` — the static catalogue

One record per skill variant, derived from tables, with tooltips attached.

```json
{
  "schema": 1,
  "kind": "ability",
  "skill_id": 222200221,
  "display_id": 6881401,
  "params": { "f5": 1, "f10": 10030401, "f14": 5, "f15": 48, "f16": 288, "f22": 8, "f24": 3 },
  "effects": [
    { "effect_id": 10030401, "f4": 3, "f18": 7, "f19": 5, "f20": 110, "f36": 7,
      "candidate_multiplier_pct": 110 }
  ],
  "tooltip": "…",
  "sources": ["BattleSkillData", "BattleEffectData", "BattleSkillDisplayData", "LangPackageTableEnusData"]
}
```

`candidate_multiplier_pct` is explicitly a **candidate**: it is filled from `f20` until a measured hit confirms or
replaces it, at which point the record gains `"multiplier_pct": 110, "multiplier_evidence": "hit:…"`.

## Join and reconciliation

```
ability.skill_id  ←→  hit.skill_id
battle.battle_id  ←→  hit.battle_id
hit.actor_id      ←→  battle.lineup[].gun_id
```

Whole-fight check: `Σ hit.damage` over one target should equal that target's starting HP plus overkill. A
mismatch means the collector missed events — the dataset is then incomplete for that fight and says so via a
`"complete": false` flag on the battle record.
