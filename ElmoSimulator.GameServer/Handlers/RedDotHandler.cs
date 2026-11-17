using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class RedDotHandler : RedDotHandlerBase
    {
        public override void HandleRedDotInfo(CS_RedDotInfo request, Connection connection)
        {
            connection.Send(new SC_RedDotInfo());
        }
    }
}
