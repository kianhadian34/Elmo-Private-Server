using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class SimCombatTutorialHandler : SimCombatTutorialHandlerBase
    {
        public override void HandleSimCombatTutorialInfoV2(CS_SimCombatTutorialInfoV2 request, Connection connection)
        {
            connection.Send(new SC_SimCombatTutorialInfoV2
            {
                Tutorial = new PAHCFJFLGII { NPMHOABEFGB = 0 },
            });
        }
    }
}
