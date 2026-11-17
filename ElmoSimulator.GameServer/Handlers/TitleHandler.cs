using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class TitleHandler : TitleHandlerBase
    {
        public override void HandleModTitle(CS_ModTitle request, Connection connection)
        {
            connection.Send(new SC_ModTitle
            {
                Title = request.Title,
            });
        }
    }
}
