using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Database.Entities;
using NTRSimulator.Database.Services;
using Serilog;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// The end-of-battle messages. <c>CS_StageResult</c> used to be dropped ("No handler for MsgCsStageResult"),
    /// which made the client retry it every ~13 ms for several seconds (`WeakNet … 10310`) and then sit on a
    /// network-wait dialog — a finished battle never resolved (P164).
    /// </summary>
    /// <remarks>
    /// Since P301 a win does three things, because doing only the first left a cleared stage showing as
    /// incomplete in the UI:
    /// <list type="number">
    /// <item>persist the clear (<see cref="IStageRecordService.RecordClear"/>),</item>
    /// <item>report progress in the reply — <c>old_ccs</c> → <c>new_ccs</c>, which the result screen and the stage
    /// list read to distinguish "cleared" from "complete",</item>
    /// <item>push <c>SC_StageRecordUpdate</c> for the affected <c>type</c> so the list updates without a relog.</item>
    /// </list>
    /// <para>
    /// **`complete_challenges` is a bit mask of objectives, not a counter** (P302, measured): bit 0 = "achieve
    /// victory", bit 1 = "all deployed units survive", bit 2 = "win within 4 turns"; `7` is a full clear and is the
    /// value every record in the old hardcoded payloads carried. Proven by setting the field directly and reading
    /// the objective panel: `1` → 1 tick, `3` → ticks 1 and 2, `5` → ticks 1 and **3** with the middle grey.
    /// <para>
    /// The client does not report what it achieved — `stageProgress` appears zero times in every captured log, and
    /// `CS_StageResult` for the observed story stages carried only `battleResult`, `ivd`, `stageCount` and two
    /// version strings. So the award is a **policy**, kept in <see cref="ObjectivesAwardedOnWin"/>, not an
    /// observation: a win currently records full credit (bit 0 | bit 1 | bit 2), matching how retail's own records
    /// looked. Change that constant the moment we can derive the objectives from battle state (turns used,
    /// surviving units) — until then a player who lost a unit still gets the "all survive" tick.
    /// </para>
    /// </remarks>
    public sealed class StageResultHandler(IStageRecordService stageRecords) : StageResultHandlerBase
    {
        /// <summary>Objective bit 0 — "achieve victory"; set by any win.</summary>
        private const uint ObjectiveVictory = 1;

        /// <summary>
        /// Objectives credited for a win. **Policy, not measurement** — see the class remarks. `7` = all three,
        /// which is what every cleared record in the pre-P296 constants carried.
        /// </summary>
        private const uint ObjectivesAwardedOnWin = 7;

        public override void HandleStageResult(CS_StageResult request, Connection connection)
        {
            if (connection.Account is null) return;

            StageSession.Last.TryGetValue(connection, out StageSession.Battle battle);

            uint stageId = battle.StageId;
            uint oldCcs = 0;
            uint newCcs = 0;

            // Only a win records progress (BattleResult_Win = 1); a loss or an exit must not mark a stage cleared.
            if (stageId != 0 && request.BattleResult == BattleResult.Win)
            {
                oldCcs = stageRecords.GetForStage(connection.Account.Uid, stageId)?.CompleteChallenges ?? 0;

                // Bits are OR-ed, never incremented: 1 -> 2 would untick "victory" if this were a count.
                newCcs = oldCcs | ObjectivesAwardedOnWin | ObjectiveVictory;

                StageRecordEntity row = stageRecords.RecordClear(connection.Account.Uid, stageId,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), newCcs, false, 0, false, 0, false);

                Log.Information("StageRecord: uid {Uid} stage {Stage} recorded as cleared (objectives {Old} -> {New})",
                    connection.Account.Uid, stageId, oldCcs, newCcs);

                PushRecordUpdate(connection, stageId, row);
            }

            Log.Information("StageResult: uid {Uid} stage {Stage} -> {Result}", connection.Account.Uid, stageId,
                request.BattleResult);

            connection.Send(new SC_StageResult
            {
                StageId = stageId,
                BattleResult = request.BattleResult,
                OldCcs = oldCcs,
                NewCcs = newCcs,
            });
        }

        /// <summary>
        /// Tells the client which record list changed, so the stage screen reflects the clear immediately.
        /// Skipped when the stage belongs to no known <c>type</c> (the client would have no list to update).
        /// </summary>
        private static void PushRecordUpdate(Connection connection, uint stageId, StageRecordEntity row)
        {
            int type = StageRecordUniverses.TypeFor(stageId);
            if (type == 0)
            {
                Log.Warning("StageRecordUpdate: stage {Stage} belongs to no known type; no push sent", stageId);
                return;
            }

            connection.Send(new SC_StageRecordUpdate
            {
                Type = type,
                Record = new StageRecord
                {
                    StageId = row.StageId,
                    FirstPassTime = row.FirstPassTime,
                    CompleteChallenges = row.CompleteChallenges,
                    NOAHEPNBHPG = row.NOAHEPNBHPG,
                    HKEGGELDDEP = row.HKEGGELDDEP,
                    MCDNPPCAFOK = row.MCDNPPCAFOK,
                    BEGDAIAHIBG = row.BEGDAIAHIBG,
                    CKEMELBKBNE = row.CKEMELBKBNE,
                },
            });

            Log.Information("StageRecordUpdate: type {Type} stage {Stage} pushed (objectives {Ccs})",
                type, stageId, row.CompleteChallenges);
        }

        public override void HandleStageResultNext(CS_StageResultNext request, Connection connection)
        {
            if (connection.Account is null) return;

            connection.Send(new SC_StageResultNext());
        }

        public override void HandleStageResultConfirm(CS_StageResultConfirm request, Connection connection)
        {
            if (connection.Account is null) return;

            connection.Send(new SC_StageResultConfirm());
        }
    }
}
