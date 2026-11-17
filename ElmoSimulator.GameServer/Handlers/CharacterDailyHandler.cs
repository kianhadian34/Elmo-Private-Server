using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class CharacterDailyHandler : CharacterDailyHandlerBase
    {
        public override void HandleGetCharacterDailyInfo(CS_GetCharacterDailyInfo request, Connection connection)
        {
                    connection.Send(new SC_GetCharacterDailyInfo
                    {
                        GGMFOMHIBNJ = { },
                    });
        }

    }
}
