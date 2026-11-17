using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class DishBagHandler : DishBagHandlerBase
    {
        public override void HandleDishBagInfo(CS_DishBagInfo request, Connection connection)
        {
            connection.Send(
            new SC_DishBagInfo
            {
                Info = new Activities
                {
                    DABKAEIBBGA = { },
                },
            }
            );
        }
    }
}
