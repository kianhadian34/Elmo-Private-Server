-- Seed one attachment per set effect, so the Lock Plan dialog lists every set.
--
-- WHY: this client build builds that card list from the set effects present in the
-- inventory (`GunWeaponMod.mod_suit_power_id`). A long-lived retail account covers
-- nearly all 33 effects, so its dialog looks complete; a fresh emulator account that
-- only ever drops the selected suit plan covers one or two. Seeding one piece per
-- power reproduces what a played-in account looks like, without touching the drop
-- rules (P356).
--
-- The definition is irrelevant to the card — only `Field5` (the set effect / power id)
-- is read — so every sample uses the same sight definition and the same roll.
--
-- Run with:  scripts\seed-set-effects.cmd
-- Remove with: DELETE FROM "WeaponMods" WHERE "Uid" = 32049064118573;

INSERT INTO "WeaponMods" ("WeaponModId", "Uid", "Level", "Field5", "Field6", "Field7", "AccountUid")
SELECT 10111353, 32049064118573, 0, p."Power", 2, 0, 1
FROM generate_series(1, 33) AS p("Power")
WHERE NOT EXISTS (
    SELECT 1 FROM "WeaponMods" w
    WHERE w."AccountUid" = 1 AND w."Field5" = p."Power"
);
