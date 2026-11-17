using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class BgmHandler : BgmHandlerBase
    {
        public override void HandleGetBgm(CS_GetBgm request, Connection connection)
        {
            connection.Send(new SC_GetBgm { JNHHAINDALC = 0 });
        }
    }
}
