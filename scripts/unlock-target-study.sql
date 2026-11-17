-- Unlock every Target Study (SimCombat) mission without clearing them one by one.
--
-- The ladder's unlock state is not a separate flag: the client asks `CS_StageRecord { type: 41 }`, the server answers
-- from `StageRecords`, and a mission counts as cleared when its row exists with the win objectives set. So writing the
-- same row a real win writes is indistinguishable from having played the mission.
--
-- The value is the one `StageResultHandler` writes (`ObjectivesAwardedOnWin 7 | ObjectiveVictory 1` = 7, the same 7
-- observed on retail's `27101` record), and the two rows this server already had from genuine clears
-- (`27101`–`27103`) carry exactly these remaining values: `NOAHEPNBHPG f`, `HKEGGELDDEP 0`, `MCDNPPCAFOK f`,
-- `BEGDAIAHIBG 0`, `CKEMELBKBNE f`. `FirstPassTime` is "unix seconds when the account first cleared it" and is only
-- written when the row is created, so a re-run never rewrites it (P289 rule).
--
-- Idempotent: an existing row only has its `CompleteChallenges` raised, never lowered.
--
-- Re-run after `scripts\reset-starter.cmd` — that script restores the starter snapshot and drops these rows.
--
--   export PATH="/c/Program Files/PostgreSQL/16/bin:$PATH"
--   psql -U postgres -d elmosimulator -f scripts/unlock-target-study.sql

\set uid 1

INSERT INTO "StageRecords"
    ("StageId", "AccountUid", "FirstPassTime", "CompleteChallenges",
     "NOAHEPNBHPG", "HKEGGELDDEP", "MCDNPPCAFOK", "BEGDAIAHIBG", "CKEMELBKBNE")
SELECT stage, :uid, EXTRACT(EPOCH FROM now())::bigint, 7, false, 0, false, 0, false
  FROM generate_series(27101, 27108) AS stage
UNION ALL
SELECT stage, :uid, EXTRACT(EPOCH FROM now())::bigint, 7, false, 0, false, 0, false
  FROM generate_series(27201, 27208) AS stage
UNION ALL
SELECT stage, :uid, EXTRACT(EPOCH FROM now())::bigint, 7, false, 0, false, 0, false
  FROM generate_series(27301, 27308) AS stage
UNION ALL
SELECT stage, :uid, EXTRACT(EPOCH FROM now())::bigint, 7, false, 0, false, 0, false
  FROM generate_series(27401, 27408) AS stage
ON CONFLICT ("AccountUid", "StageId") DO UPDATE
   SET "CompleteChallenges" = GREATEST("StageRecords"."CompleteChallenges", EXCLUDED."CompleteChallenges");

SELECT ("StageId" / 100) AS ladder, COUNT(*) AS cleared, MIN("CompleteChallenges") AS min_ccs, MAX("CompleteChallenges") AS max_ccs
  FROM "StageRecords"
 WHERE "AccountUid" = :uid AND "StageId" BETWEEN 27101 AND 27408
 GROUP BY 1
 ORDER BY 1;
