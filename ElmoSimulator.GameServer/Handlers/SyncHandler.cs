using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Utils;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class SyncHandler : SyncHandlerBase
    {
        public override void HandleSync(CS_Sync request, Connection connection)
        {
            // Seconds, not milliseconds. The client takes this value as its server clock and gates
            // banner/activity visibility on it, so the unit has to match SC_Sync's and the pinned
            // era this server's tables belong to (StaticConfig.ServerTimeUnix).
            connection.Send(new SC_Sync
            {
                Timestamp = connection.ServerTimeOverride ?? StaticConfig.ServerTimeUnix,

                // Retail sends a real value here (30, 60, … on consecutive heartbeats). Leaving it at 0
                // makes protobuf omit the field, so our SC_Sync is 6 B where retail's is 8 B - caught by
                // `replay script` comparing shapes (P283).
                ActiveTime = connection.ActiveSeconds,
            });
        }
    }
}
