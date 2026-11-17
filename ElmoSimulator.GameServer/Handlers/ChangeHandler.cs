using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// `ChangeService` requests — currently only the language switch (P300).
    /// </summary>
    /// <remarks>
    /// `MsgCsChangeLanguage` (22100) was the single most-retried request in the logs: 651 attempts with no handler,
    /// so the client re-sent it and eventually showed a network-wait dialog. The reply is an echo of the language
    /// code the client just set; nothing server-side depends on it yet.
    /// </remarks>
    public sealed class ChangeHandler : ChangeHandlerBase
    {
        public override void HandleChangeLanguage(CS_ChangeLanguage request, Connection connection)
        {
            Log.Information("ChangeLanguage: uid {Uid} -> {Language}", connection.Account?.Uid, request.NEPCNGPCCKE);

            connection.Send(new SC_ChangeLanguage { NEPCNGPCCKE = request.NEPCNGPCCKE });
        }
    }
}
