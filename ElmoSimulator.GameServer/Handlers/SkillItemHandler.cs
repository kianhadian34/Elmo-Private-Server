using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class SkillItemHandler : SkillItemHandlerBase
    {
        public override void HandleGetDelTalentSkillItems(CS_GetDelTalentSkillItems request, Connection connection)
        {
            connection.Send(new SC_GetDelTalentSkillItems());
        }
    }
}
