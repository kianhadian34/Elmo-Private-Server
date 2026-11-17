using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// `ExService` requests (P300). Only the theme list is wired so far.
    /// </summary>
    /// <remarks>
    /// **Stub, deliberately.** `MsgCsExGetThemesInfo` (23021) was retried 645 times with no handler. We hold no
    /// theme state, so the reply is an *empty* info map: the client stops retrying and renders an empty theme
    /// screen. That is better than a dropped packet (which reads as a dead network) but it is not implemented —
    /// do not report the themes feature as working until real theme data is stored.
    /// </remarks>
    public sealed class ExHandler : ExHandlerBase
    {
        public override void HandleExGetThemesInfo(CS_ExGetThemesInfo request, Connection connection)
        {
            Log.Information("ExGetThemesInfo: uid {Uid} -> empty theme list (not implemented)", connection.Account?.Uid);

            connection.Send(new SC_ExGetThemesInfo());
        }
    }
}
