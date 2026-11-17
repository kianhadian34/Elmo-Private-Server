using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class ChatNodeHandler : ChatNodeHandlerBase
    {
        public override void HandleChatNodeFetchAddr(CS_ChatNodeFetchAddr request, Connection connection)
        {
            connection.Send(new SC_ChatNodeFetchAddr
            {
                EKCAJNMIMOO = true,
            });
        }
    }
}
