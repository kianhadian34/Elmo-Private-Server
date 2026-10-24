# Handoff — Global standalone client (`2.7.4330.14886.28279.3201`)

Last updated: 2026-10-23. Read this first, then `docs/global-compatibility-audit.md` (Phase 130).

## Where things stand

- Repo `C:\Personal Programs\NTRSimulator-main`, branch `main`, last pushed commit `fd58dca`.
- **Uncommitted at handoff:** `GachaHandler.cs` (duplicate→archives, shared cumulative builder),
  `GunHandler.cs` (`HandleGunUpgrade`, roster logging), `GunService.cs` (`Grade = 0` default),
  `docs/global-compatibility-audit.md` (P130.6/P130.7). Build is clean; nothing committed since `fd58dca`.
- Account `uid 1` was reset to starter: Nemesis `1008` + Groza `1017`, both **Grade 0**, weapons
  `11009`/`11023` linked, 0 items, 2 costumes. Backup: `scratch/p140/save-backup/`.

### Running it

```
# server (env vars live in this script — do not retype them by hand)
bash "$HOME/AppData/Local/hermes/cache/scratch/p133/start-server.sh" <logpath>

# client (watch-and-inject launcher)
cd "C:/Personal Programs/NTRSimulator-main/daiyan-patcher-0.2.0/target/release" && ./launcher.exe
```

Env for the standalone run: `NTR_CLIENT_VERSION=2.7.4330.0.0`, `NTR_GAME_CLIENT_VERSION=2.7.4330`,
`NTR_STC_VERSION=1186541`, `NTR_CODE_RES_VERSION=2.7.4330`,
`NTR_RES_VERSION=2.7.4330.14886.28279`, `NTR_BINARY_VERSION=2.7.4330.3201`,
`NTR_MUST_UPDATE_CLIENT=14631.28279`, `NTR_MUST_UPDATE_BIN=3201`, `NTR_MUST_UPDATE_STC=1181802`,
`NTR_RES_CDN`/`NTR_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod`.

Client tree: `F:/Exilium Standalone Global/GF2Exilium/GF2 Game`. DB: PostgreSQL 16, `ntrsimulator`,
password in `NTRSimulator/appsettings.json`. Client log: `GF2_Exilium_Data/LocalCache/Log/*.bin_c1`
(UTF-16LE).

## Fixed and verified in game this session

1. **Doll invisible after a draw** — the draw reply never refreshed the roster. Now sends
   `SC_Guns` + `SC_GunWeapons` after the save.
2. **Default outfits shown as locked** — owning a doll never granted its outfit. `CostumeEntity` is
   now granted with the doll (`Costumes` went 0 → 2).
3. **Refitting room dropped dolls; un-obtained list collapsed** — *root cause*:
   `LobbyHandler.HandleLobbyGetGunSetting` returned **every doll in the game** (`1001–1078`)
   regardless of ownership, so the client's "player's set" contradicted `SC_Guns` on every rebuild and
   it intermittently dropped an entry. Now built from `IInventoryService.GetPlayerInventory<GunEntity>`.
4. **Duplicates** — a second copy now grants 30 archive items instead of nothing; new dolls start at
   `Grade = 0` (was hardcoded 6); `HandleGunUpgrade` implemented (30 archives → +1 grade, cap V6).

## Open issues

1. **Banner disappears by itself after rendering.** Contract: `SC_GetGachaCumulativeInfo.EMFOHMKKMKA`
   = `bannerId → KBDFEEOPPJK { GachaTimes: uint, Rewards: RepeatedField<uint> }`. We now fill `Rewards`
   from `ActivityGachaGroupData` (`Group` == `banner % 1000` → `GachaGroup` ids) joined to
   `ActivityGachaRewardData` ordered by `Id`, capped at the counter — via one shared
   `BuildCumulativeInfo(uid)` used by both the login handler and the draw reply. Banner renders, then
   vanishes with **no client request** in between, so the client re-evaluates locally. Next: diff our
   payload across two fetches; suspect `4101` (`times 0`, `rewards 0`) is treated as invalid.
2. **Pity mismatch** — the banner advertises "80 access(es) guarantee"; `HardPity = 50`. Config 101's
   track is 5 groups / 51 reward rows, so 80 is a separate pity counter, not track length.
3. `HandleGachaOnetime` is unimplemented → the single **Access** button does nothing.
4. **Gacha result cards never render** — client `NullReferenceException` inside
   `COBJOAICOKI.BLMGMJOJNEB(PBABIMBONIA)`; suspect a null field on weapon drops, not bad ids.
5. Archive item id assumed `doll*10 + 1` — unverified. Confirm the item name in game
   (`"<Doll>'s Neural Archive"`); if wrong, change the one constant.

## Dead ends — do not retry

- `LocalCache/Data/Table/*.bytes` are **not read** by the client: deleting `CostumeData.bytes` changed
  nothing, no error, file not recreated. All table patching there was inert.
- Bundles are not a table source: GF2's XOR is invertible (`scratch/p138/gf2bundle.py`, key =
  `header ^ "UnityFS\0"+version`, first `0x8000` bytes), but all **8,055** bundles were decrypted and
  contain **zero** table `TextAsset`s and no `Skin_0001` marker.
- Completing `CostumeData` (53 → 104 rows) had **no effect**; pointing a doll at another doll's costume
  empties the entire room.
- `CostumeId = 0` is **not** "no outfit" — it breaks the refitting room outright.
- Missing-table log noise (`500261`, `63408–63410`) belongs to `AchievementChallengeData` /
  `Rouge2ChipPoolData`; unrelated to dolls.

## Useful scratch tooling

| Path | Purpose |
|---|---|
| `scratch/p133/start-server.sh` | canonical server launch (all env vars) |
| `scratch/p135/table_probe2.py` | read `.bytes` tables into `(field, value)` pairs |
| `scratch/p137/fill_costumes.py` | append rows to a `.bytes` table (verified re-parse before swap) |
| `scratch/p138/gf2bundle.py` | decrypt / re-encrypt GF2 `.bundle` (XOR, lossless) |
| `scratch/p139/marker.py` | snapshot + diff the client log around a reproduction |
| `scratch/p140/save-backup/` | CSVs of the pre-reset save |
