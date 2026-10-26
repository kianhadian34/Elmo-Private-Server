using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using Serilog;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// The end-of-battle messages. <c>CS_StageResult</c> used to be dropped ("No handler for MsgCsStageResult"),
    /// which made the client retry it every ~13 ms for several seconds (`WeakNet … 10310`) and then sit on a
    /// network-wait dialog — a finished battle never resolved (P164).
    /// </summary>
    public sealed class StageResultHandler : StageResultHandlerBase
    {
        public override void HandleStageResult(CS_StageResult request, Connection connection)
        {
            if (connection.Account is null) return;

            StageSession.Last.TryGetValue(connection, out StageSession.Battle battle);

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
