using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Utils;

namespace NTRSimulator.GameServer.Handlers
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
                ActiveTime = 0

            });
        }
    }
}
