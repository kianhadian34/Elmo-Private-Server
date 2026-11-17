using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class TimerHandler : TimerHandlerBase
    {
        public override void HandleTimers(CS_Timers request, Connection connection)
        {
            connection.Send(new SC_Timers());
        }
    }
}
