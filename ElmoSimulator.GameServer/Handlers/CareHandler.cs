using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class CareHandler : CareHandlerBase
    {

        public override void HandleCareInfo(CS_CareInfo request, Connection connection)
        {
                    connection.Send(new SC_CareInfo
                    {
                        DHJDFODDKMI = { },
                        Plans = { },
                        EBHBLOKHAJL = false,
                    });
        }
    }
}
