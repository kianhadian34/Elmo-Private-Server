# Guild and Gunsmoke Frontline — what the server answers, and what it cannot

The guild screen (`Guild` → **Gunsmoke Frontline**) is the least wired surface in the server: the guild record exists,
the event screen renders, and the event itself does not open. This page records the messages, the retail shapes that
were decoded for them, and precisely how far the working state reaches.

Written 2026-11-20 (audit P507) on build `3.0.5400` with the clock pinned to `2027-01-04`.

## 1. The messages

| id | message | handler | state |
|---:|---|---|---|
| 21905 | `CS_GuildInfo` → `SC_GuildInfo` | `GuildHandler.HandleGuildInfo` | answered, corrected against retail (§3) |
| 21952 → 21953 | `CS/SC_GetGuildBattleMissionInfo` | `GuildHandler.HandleGetGuildBattleMissionInfo` | **was an empty method**; now answers retail's record (§2) |
| 10450 → 10451 | `CS/SC_Plan` type **22** | `PlanHandler.HandlePlan` `case 22` | served: id `220002` (§2) |
| 11101 etc. | guild member list, quests, shop | partial | out of scope here |

**A one-second spinner in this client means an unanswered `CS_*`.** The guild-battle screen polls once per second and
shows a spinner while nothing comes back — no error, no log line in the client. That is the tell, and it is worth
checking before looking at the UI: if a surface spins on a one-second beat, the request is arriving and the reply is
missing or rejected.

## 2. The event's two halves, decoded from retail

Both shapes come from captures on disk, not from inference:

**The mission record** — `SC_GetGuildBattleMissionInfo` (21953), `steam3.0-5388-growth-data.pcap`, **53 B**:

```
f1 season_id 10033   (season 33 — the event numbers seasons as 10000 + n)
f2 2                 (two phase types; season 33's page lists Corrosion + Hydro)
f3 35751
f4 1045998
f5 [1..16]           (day entries)
f6 [1..20]
```

`steam9.pcap` carries a **9-byte** variant with only `f3 = 246060` and `f4 = 6033610`, and elsewhere type 22 is a bare
2-byte `{type: 22}` — so an empty plan and a short record are both legitimate retail answers in the right session.

**The plan that opens it** — `SC_Plan` (10451) type **22**, `steam3.0-5388-growth-data.pcap`:

```
id 220002 · type 22 · open 1793264400 (2026-10-29 09:00 UTC) · close 1795028399 (2026-11-18 18:59 UTC) · no args
```

That three-week window brackets the Season 33 dates. **The plan id is not derived from the season number**: the season
is `10033`, the plan that opens it is `220002`. Serving the season id as the plan id opens onto nothing.

### How far it gets

`PlanHandler case 22` serves `220002` with a window anchored on `StaticConfig.ServerTimeUnix` (so it follows the pin),
and the mission reply mirrors retail's 53-byte record. The screen **renders** and no longer spins; the banner still
prints `Gunsmoke Frontline will open in` with no value, and the client keeps polling once a second.

`[INFERRED]` The record is being **rejected, not ignored**: it answers 2,208 of 2,215 polls and the client asks again.
The strongest candidate is that retail's values do not resolve on this build — `f3 = 35751` is **no row** in
`EnemyData` or `GuildwarMonsterData`, and `f4 = 1045998` appears in **no table at all**. Those came from a **Haoplay
`3.0.5388`** session; this client is Darkwinter `3.0.5400`. A record naming a season whose boss and instance do not
exist locally is exactly the shape a validating client rejects.

**Do not chase this further without new evidence** (a capture from this build while a real Gunsmoke season is live, or
the client's own code — which is IL2CPP with encrypted metadata). Field-by-field guessing has already been tried twice.

## 3. The guild record — the negative experience bar

`SC_GuildInfo` carries an obfuscated record. Retail's (652 B, same capture):

```
f1 id 101880 · name "Waifu Warriors" · level 28 · exp 977480
f7 40 · f9 4 · f10 3 · f11 1793562947 (2026-11-01 19:55) · f17 2
f15 [21,22,20] · f16 [14,14,11,17,22,15,18,21,16,12]
quest_id 10001 · season_id 10033 · 60
```

Ours was incoherent three ways, all now corrected:

| Field | Was | Now | Why it mattered |
|---|---|---|---|
| `level` / `exp` | 23 / 32 | **28 / 977480** | a high level with near-zero experience: the card rendered `Lv. 8  −316528 / 172800` |
| `f11` | 123123 — the **guild id** | `StaticConfig.ServerTimeUnix` | it is a timestamp in retail; the id was written into a time field |
| `quest_id` / `season_id` | 10004 / 10032 | **10001 / 10033** | off by one on the season, and the plan that opens it is 220002 |

`[INFERRED]` the exact arithmetic behind the negative bar; what is certain is that retail's exp is five orders of
magnitude larger, so ours was never a valid pair.

## 4. Bosses — what exists, and what "Typhon" is

| Claim | Evidence |
|---|---|
| Guild-war bosses are `GuildwarMonsterData` (109 rows) | names: `Aegis`, `Atlas`, `Berserker`, `Nemertea`, `Rhino`, `Scourge`, `Tank`, `Unmoorer`, `Urokrake`, … |
| Season 33's boss is **Temblor Titan** | the localised objective `Eliminate the Temblor Titan`, alongside `Eliminate the Nemertea`, `Sextans`, `Darture`, the `Ravn`, `Bellator 137 and Bellator 212`, the `Storm Titan` |
| **Typhon is not a Gunsmoke boss** | he is an `EnemyData` story boss, behaviour tree `BT/BOSSBT/5735/BOSSBT_57351.bt`, and appears in the LangPackage only as narrative text |
| `Storm` / `Titan` in any `Guildwar*` table | **none** — those names exist only as localized strings |

So "make Typhon work in the season" has no data behind it on this build; the event's boss roster is the monster table
above, and the season-to-boss mapping is `GuildwarMonsterSequenceData` (rows `1..n`).

## 5. What is open

1. The event window (the banner's countdown) — see §2; blocked on client-side validation, not on a missing message.
2. The boss card inside the event — cannot be judged until the window resolves.
3. Guild member list, quests and shop are still placeholder replies.
