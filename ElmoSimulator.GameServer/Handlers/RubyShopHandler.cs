using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class RubyShopHandler : RubyShopHandlerBase
    {
        public override void HandleGetRubyShopInfo(CS_GetRubyShopInfo request, Connection connection)
        {
                    connection.Send(new SC_GetRubyShopInfo
                    {
                        CIMEBELLALJ = { },
                    });
        }

    }
}
