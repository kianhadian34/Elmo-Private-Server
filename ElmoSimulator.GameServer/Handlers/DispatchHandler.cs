using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class DispatchHandler : DispatchHandlerBase
    {
        public override void HandleGetDispatchInfo(CS_GetDispatchInfo request, Connection connection)
        {
                    connection.Send(new SC_GetDispatchInfo
                    {
                        HLIHNOCKGLD = { },
                    });
        }

    }
}
