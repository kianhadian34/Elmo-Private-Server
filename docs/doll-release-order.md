# Doll release order and the unreleased dolls shipped in 3.0.5400

`GunData` carries a **gapless release ordinal** in field 70 (`1…67`), and the 3.0.5400 client ships full
rows for dolls that have not been released yet. This is the reference for which is which, so a future
session does not have to re-derive it.

Measured 2026-10-29 against `F:\Exilium Standalone Global\...\LocalCache\Data\Table\GunData.bytes`
(67 rows) and `.../us/GachaData.bytes` (219 banners).

## What the field is

| Field | Meaning | Evidence |
|---|---|---|
| `GunData.f70` | release ordinal | values `1…67`, **no duplicates, no gaps**, and `63` dolls ordered identically by id and by ordinal |
| `GunData.f38` | default costume id | `11<dollid>00` pattern, e.g. Welrod `1106300` |
| `GunData.f40` | signature weapon stc id | e.g. `11063` |
| `GachaData.f30` | featured doll of a banner | decimal **string**, e.g. `"1063"` |

A doll with a `GunData` row but **no banner in `GachaData` that features her** is content shipped ahead of
its release.

## The tail of the release order

| Ordinal | Doll id | Name | Featured in a banner? |
|---:|---:|---|---|
| 56 | 1074 | OTs14 | yes (236001, ended) |
| 57 | 1075 | NemesisGnosis | **no** |
| 58 | 1076 | Soppo | yes (242001, ended) |
| 59 | 1077 | Mityl | yes (248001, ended 2026-10-29) |
| **60** | **1063** | **Welrod** | **yes — 257001, live** |
| **61** | **1078** | **Faelynn** | **yes — 240001, live** |
| **62** | **1079** | **Koleda** | **yes — `246001`, live since 2026-11-19 16:30** (table `1212770`; she had no banner in `1199858`) |
| **63** | **1080** | **Asteria** | **no — not released** |
| **64** | **1081** | **Eagletta** | **no — not released** |
| **65** | **1082** | **Cecilia** | **no — not released** |
| **66** | **1083** | **Agent** | **no — not released** |
| **67** | **1084** | **Colphne Doppelgaenger** | **no — not released** |

Welrod sits at ordinal **60**, i.e. she is the second‑newest release, and Faelynn at **61** is the newest.
Everything after them (**1079–1084**) is future content with complete data.

### The two older odd ones

| Doll | Ordinal | Why it looks odd |
|---|---:|---|
| `1061` Balthilde | 44 | low ordinal (an old release) but **no banner ever features her** — an event/alt doll, not a future one |
| `1075` NemesisGnosis | 57 | same shape: alternate form released without a banner |

They are **not** unreleased content — their ordinals place them in the past — but treating "no banner" as
"future" would put them in the wrong bucket.

### What "shipped data" does and does not mean for the future dolls

`1080` and `1082` can be **owned and played** on this build once a banner carries them (P505), and they appear in
*Doll(s) Not Obtained* at a 2027 pin without any banner at all — the client's visibility gate is a date, not a table row.

**`1081` Eagletta is the exception: she is complete in every table and still does not render.** She has her `GunData`
row, her portrait row and prefab, her tips and talent rows, a resolved pattern core (`64`) and her own
`Weapon_Eagletta_5` (`10813`); she can be granted and the server pushes her in the roster, but the client filters her out
at every date pin from January to June 2027 with **no exceptions logged**. Nothing readable is missing —
[`asset-bundles.md`](asset-bundles.md) explains why the asset toolchain cannot settle it either, and audit P506 has the
full probe record. Do not spend another evening on her without reading that chapter first.

## What data the unreleased dolls actually have

For each of `1079`–`1084`, the row is complete enough to use:

* name (`f5`, e.g. `KoledaSSR`), rarity, class, grade;
* default costume id (`f38`, `1107900`…`1108400`) and signature weapon (`f40`, `11079`…`11084`);
* no `CostumeData` row (that table stops at `1036` in the pristine 3.0 data — a separate, unrelated gap);
* **a signature weapon that is easy to miss**: `f40` is *not* a `GunWeaponData` id. The real rows follow the doll id —
  Asteria `1080 → 10803`, Eagletta `1081 → 10813`, Cecilia `1082 → 10823` — all `Weapon_<Doll>_5`, and all present;
* **no banner**: true of the `1199858` table set this page was written against — the id appears nowhere in
  `GachaData`, neither as a featured `f30` string nor in the banner windows. **No longer true of `1212770`**: the
  2026-11-19 update added nine banners, and `246001` features Koleda (`f30 = "1079"`, `f35 =
  Img_GashaponMainTab_Chr_Koleda`, window 2026-11-19 16:30 → 2026-12-10). She is therefore *obtainable* on the current
  table set — and owning her is safe: P503 cleared her of the room collapse, which was a hardcoded `1082` fixture in the
  pull bundle, and P504 fixed the costume rule that broke Ksenia `1036`.

So they can be granted server-side today (GunEntity + weapon + costume) even though no banner sells them.

## Visibility gate — measured, 2026-10-29 (P243)

The unreleased dolls are **fully modelled**: Asteria (`1080`) rendered in the refitting room while unowned,
with a 3D model, stats `108/250/71`, Support/Physical and "Obtain Methods: Targeted Procurement".

Which of them the client *shows* is gated by its clock (server-supplied via `SC_Sync.timestamp`):

| Clock | Visible |
|---|---|
| 2026-10-30 (baseline) | none of the six |
| 2026-12-13 | Koleda, **Asteria** |
| 2027-01-27 | + **Cecilia** |
| 2027-02-26 / 2027-04-12 / 2027-05-27 | unchanged — **Cecilia is the last** |

Three conclusions:

* the gate is **not** the release ordinal — Eagletta (`64`) never appears while Cecilia (`65`) does;
* there is a hard stop at Cecilia; +210 days changes nothing;
* no loose table carries the date: no row pairs a future doll with an epoch, `GunData.f72` is `1` on one
  row, `LobbyGunData` is one identical-shaped row per doll. The schedule is in compiled data.

Practical consequence: to show Koleda/Asteria/Cecilia, pin the clock forward **and** extend the current
banners' `end_time` (+2 years, P147's single `int64` write) so the rail does not empty.

## What is *not* in the data

Nothing above `1084` exists in any table: a scan of all root tables for doll-like ids `1085–1200` returns
only unrelated id spaces (`AchieveCounterRuleData` and friends). **`1084` is the end of the shipped data.**

## Practical consequences for the emulator

* Do **not** advertise these on the Procurement rail: `SC_GachaList` does not control the rail anyway
  (P145), and there is no banner row to back one.
* If one is granted by hand, the refitting room will list it — the room's roster comes from `SC_Index`
  type 10 × ownership, and that map is built from `GunData`, so unreleased dolls are already present in
  the "not obtained" tab by design (P242).
* When a future patch adds banners for `1079+`, only `GachaData` should change; the doll rows are already
  here. If a patch instead re-numbers ids, re-derive this table from `f70` rather than trusting the ids.

## Reproduce

```python
# GunData: id -> (name, release ordinal, costume, weapon)
# GachaData (us/): banners, featured doll = f30 (decimal string), window = f7/f8
# a doll with a GunData row and zero f30 mentions is unreleased
```
