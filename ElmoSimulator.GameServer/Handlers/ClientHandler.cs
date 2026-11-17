using Google.Protobuf;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class ClientHandler : ClientHandlerBase
    {
        public override void HandleClientReachCount(CS_ClientReachCount request, Connection connection)
        {
            connection.Send(new SC_ClientReachCount
            {
                LJJEFHEDHLB = request.BDDOIKKHJFH,
                JILCADDFLNO = request.JILCADDFLNO,
            });
        }
    }
}
