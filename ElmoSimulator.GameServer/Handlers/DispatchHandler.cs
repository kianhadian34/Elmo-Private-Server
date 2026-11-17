using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The Control Room's dispatch board — which places exist, who is stationed where, and for how long.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **Read path only (P494).** `CS_GetDispatchInfo` (12566) used to answer with an **empty map**, which is why the
    /// room had nothing to draw. It now answers one entry per place, keyed by the client's own place id from
    /// `ControlRoomDispatchPlaceData` — ten places, `1001`–`1010`, each declaring its two tags (`f4`), a duration
    /// (`Duration`, 72 000 s) and its reward ids (`BaseReward`, `Coin1`).
    /// </para>
    /// <para>
    /// **Not implemented yet:** the assignment side — `CS_ControlRoomDispatch` (place + the doll ids),
    /// `CS_ControlRoomAbortDispatch`, `SC_ControlRoomDispatchSettle`, `CS_GetDispatchReward` and
    /// `CS_ControlRoomDispatchReward`. Who may be stationed is decided by `ControlRoomDispatchTagData` (tag → the dolls
    /// that belong to it, five tags). Until that exists the reply carries no tasks, which is also exactly what a fresh
    /// account looks like, so the screen can be read against a known-empty state.
    /// </para>
    /// </remarks>
    public sealed class DispatchHandler(ITableService tableService) : DispatchHandlerBase
    {
        public override void HandleGetDispatchInfo(CS_GetDispatchInfo request, Connection connection)
        {
            SC_GetDispatchInfo reply = new();

            foreach (ControlRoomDispatchPlaceData place in tableService.GetTable<ControlRoomDispatchPlaceData>())
            {
                reply.HLIHNOCKGLD[place.Id] = new DOPIFNOBECD
                {
                    RefreshTime = 0,
                    NAHGIEIHEAE = 0,
                };
            }

            Log.Information("GetDispatchInfo: {Places} places, none staffed", reply.HLIHNOCKGLD.Count);

            connection.Send(reply);
        }
    }
}
