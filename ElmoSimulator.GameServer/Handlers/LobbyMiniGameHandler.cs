using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class LobbyMiniGameHandler : LobbyMiniGameHandlerBase
    {
        public override void HandleLobbyMiniGameInfo(CS_LobbyMiniGameInfo request, Connection connection)
        {
                    connection.Send(new SC_LobbyMiniGameInfo
                    {
                        PDGDDBPGDKD =
                        {
                            {
                                2u,
                                new HMDODOBKKND
                                {
                                    MPNGHAKGLDM = false,
                                    KOPDKBOLABF = { },
                                    ShootspaceData = null,
                                    DoodleJumpData = null,
                                }
                            },
                            {
                                1u,
                                new HMDODOBKKND
                                {
                                    MPNGHAKGLDM = false,
                                    KOPDKBOLABF = { },
                                    ShootspaceData = null,
                                    DoodleJumpData = null,
                                }
                            },
                        },
                    });
        }
    }
}
