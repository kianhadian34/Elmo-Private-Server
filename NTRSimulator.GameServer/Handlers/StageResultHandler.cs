using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Database.Services;
using Serilog;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// The end-of-battle messages. <c>CS_StageResult</c> used to be dropped ("No handler for MsgCsStageResult"),
    /// which made the client retry it every ~13 ms for several seconds (`WeakNet … 10310`) and then sit on a
    /// network-wait dialog — a finished battle never resolved (P164).
    /// </summary>
    public sealed class StageResultHandler(IStageRecordService stageRecords) : StageResultHandlerBase
    {
        public override void HandleStageResult(CS_StageResult request, Connection connection)
        {
            if (connection.Account is null) return;

            StageSession.Last.TryGetValue(connection, out StageSession.Battle battle);

            // Only a win records progress (BattleResult_Win = 1); a loss or an exit must not mark a stage cleared.
            if (battle.StageId != 0 && request.BattleResult == BattleResult.Win)
            {
                stageRecords.RecordClear(connection.Account.Uid, battle.StageId,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 0, false, 0, false, 0, false);

                Log.Information("StageRecord: uid {Uid} stage {Stage} recorded as cleared",
                    connection.Account.Uid, battle.StageId);
            }

            Log.Information("StageResult: uid {Uid} stage {Stage} -> {Result}",
                connection.Account.Uid, battle.StageId, request.BattleResult);

            connection.Send(new SC_StageResult
            {
                StageId = battle.StageId,
                BattleResult = request.BattleResult,
            });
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
