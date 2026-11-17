using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class RecordRoomHandler : RecordRoomHandlerBase
    {
        public override void HandleRecordRoom(CS_RecordRoom request, Connection connection)
        {
            connection.Send(new SC_RecordRoom
            {
                Storys = { },
            });
        }
    }
}
