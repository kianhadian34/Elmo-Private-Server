# Handoff — Global standalone client (`2.7.4330.14886.28279.3201`)

Last updated: 2026-10-24. Read this first, then `docs/global-compatibility-audit.md` (Phase 131).

## Where things stand

- Repo `C:\Personal Programs\NTRSimulator-main`, branch `main`, last pushed commit `fd58dca`.
- **Uncommitted at handoff:** `GachaHandler.cs` (duplicate→archives, shared cumulative builder, P132
  rates/floor/pity), `GachaRules.cs` (new, P132), `GunHandler.cs` (`HandleGunUpgrade`, roster logging),
  `GunService.cs` (`Grade = 0` default), `StaticConfig.cs` + `SyncHandler.cs` + `LoginHandler.cs` +
  `TimewarpCommand.cs` (pinned seconds server clock, P131), `docs/global-compatibility-audit.md`
  (P131, P132). Build is clean (0 errors); nothing committed since `fd58dca`.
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

## Hard rule: never inject into the Steam-managed install

`C:\Personal Programs\Steam\steamapps\common\EXILIUM` is the store-managed copy. It is read-only for
inspection and **must never be injected, patched or launched by us**. Steam relaunches it unpatched at
login anyway, so injecting there achieves nothing and modifies a binary the user did not ask us to touch.

How this goes wrong: `launcher`'s watch loop matches on **process name** (`GF2_Exilium.exe`), so a
Steam copy running alongside the standalone client is a valid match. `validate_target()` already
refuses paths containing `steamapps` or outside the recognised install dirs — but the watch loop was
not calling it, so it injected there.

Now guarded: `watch_and_inject` validates `image_of(pid)` through `validate_target()` before
`OpenProcess`, logs `skipping pid <n>: <reason>` and marks the pid handled. Any new injection path must
call the same guard; **never** match on process name alone.

## Resetting the account to starter state

Starter state = Nemesis `1008` + Groza `1017`, both Grade 0, each with its default weapon, no items,
only their two default costumes.

**Back up first** — `psql` is a native Windows binary, so it cannot read MSYS paths like `/c/Users/...`;
use `C:/Users/...`:

```bash
export PATH="/c/Program Files/PostgreSQL/16/bin:$PATH"
PW=$(grep -oE 'Password=[^";]*' NTRSimulator/appsettings.json | head -1 | cut -d= -f2-); export PGPASSWORD="$PW"
B="C:/Users/IMMorTal34/AppData/Local/hermes/cache/scratch/pNNN/save-backup"; mkdir -p "$B"
for t in Guns Weapons Items Costumes GachaProgress; do
  psql -w -U postgres -h 127.0.0.1 -d ntrsimulator -c "\copy (SELECT * FROM \"$t\") TO '$B/$t.csv' CSV HEADER"
done
```

```sql
BEGIN;
DELETE FROM "Weapons" WHERE "GunId" NOT IN (SELECT "Id" FROM "Guns" WHERE "GunId" IN (1008,1017));
DELETE FROM "Guns"    WHERE "GunId" NOT IN (1008,1017);
DELETE FROM "Items"   WHERE "AccountUid" = 1;
DELETE FROM "Costumes" WHERE "CostumeId" NOT IN (1100800, 1101700);
UPDATE "GachaProgress" SET "Step" = 0;
UPDATE "Guns" SET "Grade" = 0, "Level" = 1, "Exp" = 120, "Energy" = 120;
COMMIT;
```

### The trap

`Weapons.GunId` is a **foreign key to `Guns.Id` (the row id), not to the doll id**. After the guns are
deleted and re-created, their row ids change, and the weapon rows still pointing at the old ids get
swept by the first `DELETE` — leaving both starter dolls weaponless while `Guns.WeaponId` references
rows that no longer exist. Always re-create the weapons and relink:

```sql
INSERT INTO "Weapons" ("WeaponId","Level","CurExp","BreakTimes","GunId","TimeCreated","AccountUid","Flags","EquippedSkinId","EquippedModIds")
SELECT 11009,1,0,1,g."Id",now(),1,0,0,'{}' FROM "Guns" g WHERE g."GunId"=1008;
INSERT INTO "Weapons" ("WeaponId","Level","CurExp","BreakTimes","GunId","TimeCreated","AccountUid","Flags","EquippedSkinId","EquippedModIds")
SELECT 11023,1,0,1,g."Id",now(),1,0,0,'{}' FROM "Guns" g WHERE g."GunId"=1017;
UPDATE "Guns" g SET "WeaponId" = w."Id" FROM "Weapons" w WHERE w."GunId" = g."Id";

-- verify (expect 2/2/0/2 and both weapons resolved)
SELECT (SELECT count(*) FROM "Guns") guns, (SELECT count(*) FROM "Weapons") weapons,
       (SELECT count(*) FROM "Items") items, (SELECT count(*) FROM "Costumes") costumes;
SELECT g."GunId", g."Grade", g."WeaponId", w."WeaponId" AS weapon_def
FROM "Guns" g LEFT JOIN "Weapons" w ON w."Id" = g."WeaponId" ORDER BY g."GunId";
```

Then restart the server and relaunch the client — the roster is sent at login, so an in-place reset is
not visible until re-login.

## Restarting game + server (the loop to use for every test)

Every change needs the server restarted, and the client relaunched through the launcher so the hook
re-injects. These exact commands are proven on this host; run them in this order.

```bash
# 1. stop everything (MSYS_NO_PATHCONV keeps PowerShell seeing native paths)
export MSYS_NO_PATHCONV=1
powershell -NoProfile -Command "Get-Process GF2_Exilium,launcher,NTRSimulator -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id \$_.Id -Force }"
sleep 3

# 2. build (with the processes stopped, otherwise the DLLs are locked and you get CS errors)
export PATH="/c/Program Files/dotnet:$PATH"
cd "C:/Personal Programs/NTRSimulator-main" && dotnet build NTRSimulator.sln | grep -E 'error CS|Build succeeded|Error\(s\)'

# 3. start the server as a TRACKED BACKGROUND PROCESS (never with a bare `&`)
#    terminal(background=true, command='bash "$HOME/AppData/Local/hermes/cache/scratch/p133/start-server.sh" <logpath>')
#    then health-check it in a separate call — the server needs ~16 s to bind:
sleep 16 && python -c "
import ssl,urllib.request
ctx=ssl.create_default_context(); ctx.check_hostname=False; ctx.verify_mode=ssl.CERT_NONE
print(urllib.request.urlopen('https://127.0.0.1/zone/gatelist?version=2.7.4330.0.0&type_id=3&game_channel_id=5', timeout=10, context=ctx).status)"

# 4. relaunch the client (launcher watches for the process and injects daiyan.dll)
cd "C:/Personal Programs/NTRSimulator-main/daiyan-patcher-0.2.0/target/release"
./launcher.exe > "<logpath>" 2>&1 &
sleep 8 && grep -c Injected "<logpath>"     # must print 1
```

Rules that save time:

- **Never** background with `&` inside a foreground `terminal` call — the tool rejects it. Use
  `background=true` for anything long-lived, then health-check separately.
- Killing the server between builds is mandatory; file locks produce ~14 phantom `error CS` lines.
- The client must be closed before editing anything it loads; the launcher re-injects on relaunch.
- After a restart, `grep` the new server log for the lines the change is supposed to emit — do not
  assume it took effect because the build succeeded.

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
5. **Banners vanishing by themselves (P131)** — not a payload defect. `SC_Sync.timestamp` is Unix
   **seconds**; the 30 s heartbeat sent **milliseconds**, so the client's server clock jumped ~1007×
   on the first heartbeat and every schedule window closed at once. The clock is now pinned in
   `StaticConfig.ServerTimeUnix` (`1779518860` = 2026-05-23, four days inside the advertised banner
   window), used by both the login bundle and `SyncHandler`; `NTR_SERVER_TIME` overrides, `/timewarp`
   still wins. Verified in game: banners persist.
6. **Gacha distribution (P132)** — character banners now draw at the disclosed **base** rates (Elite
   0.6 %, Standard doll 3 %, Standard weapon 3 %), the 10th access re-normalises over the three
   non-retired outcomes instead of cutting at an absolute 3 %, and pity is per banner (80 for
   characters) instead of a global 50. Free pulls, permanently open banners, no carry-over.

## Open issues

1. ~~**Banner disappears by itself after rendering.**~~ **Closed in P131** — the cause was the server
   clock, not the cumulative payload: `SC_Sync.timestamp` is seconds, the heartbeat sent milliseconds.
   Contract kept for reference: `SC_GetGachaCumulativeInfo.EMFOHMKKMKA` = `bannerId → KBDFEEOPPJK
   { GachaTimes: uint, Rewards: RepeatedField<uint> }`, filled by the shared `BuildCumulativeInfo(uid)`.
   The earlier suspicion that `4101` (`times 0`, `rewards 0`) was "treated as invalid" was **wrong**.
2. ~~**Pity mismatch**~~ **Closed in P132** — character banners use 80, the 50 belonged to a special
   banner type. Pity is now per banner in `GachaRules.PityFor` and read by the draw, the reply's
   `GachaRecord`/`GachaDetails` limits and `SC_Record.guarantee`.
3. ~~**`HandleGachaOnetime` unimplemented**~~ **Implemented** — single Access pulls share the same
   counter and now carry a non-null `Gacha` record so the result card cannot fault.
4. **Gacha result cards never render** — client `NullReferenceException` inside
   `COBJOAICOKI.BLMGMJOJNEB(PBABIMBONIA)`; suspect a null field on weapon drops, not bad ids.
5. ~~Archive item id assumed `doll*10 + 1`~~ **Wrong — fixed in P136.** The archive is
   `GunData.CoreItemId` (Groza 1017 → **4017**); `doll*10+1` pointed at ids that exist in no table and
   collided with real weapon ids. Existing phantom/inflated `Items` rows were repaired in P136.3.
6. **Duplicate conversion in the result grid (cosmetic, closed pending capture).** The full-screen reveal
   shows the `+30` chip correctly and the archives are granted and visible in the refitting room, but the
   side-by-side grid still labels the card NEW and shows no chip. Every `UserDropCache` field and both
   index messages have been varied; the grid does not read the drop payload. Needs a retail capture —
   see P138.3 for the full matrix of what was tried.
7. **Gacha sprawl** — `NTR_GACHA_MINIMAL=1` still suppresses the ~19-message side-effect batch, and
   `NTR_GACHA_COUNTERS` is still off.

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
