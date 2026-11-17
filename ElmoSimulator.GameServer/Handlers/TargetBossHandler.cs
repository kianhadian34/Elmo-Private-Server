using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// `TargetBossService` requests (P300).
    /// </summary>
    /// <remarks>
    /// **Stub, deliberately.** `MsgCsTargetBossGetInfo` (2xx) was retried 201 times with no handler. The reply
    /// carries two `map<uint32,uint32>` fields — boss id to state — and we hold no target-boss progress, so both
    /// maps are empty: the screen opens with nothing listed instead of spinning. Real state needs a persistence
    /// table, which does not exist yet.
    /// </remarks>
    public sealed class TargetBossHandler : TargetBossHandlerBase
    {
        public override void HandleTargetBossGetInfo(CS_TargetBossGetInfo request, Connection connection)
        {
            Log.Information("TargetBossGetInfo: uid {Uid} -> empty boss state (not implemented)", connection.Account?.Uid);

            connection.Send(new SC_TargetBossGetInfo());
        }
    }
}
