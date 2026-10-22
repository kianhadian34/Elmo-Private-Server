using Microsoft.AspNetCore.Mvc;

using NTRSimulator.SDKServer.Models;
using NTRSimulator.SDKServer.Services;

using Serilog;

namespace NTRSimulator.SDKServer.Controllers
{
    /// <summary>
    /// HaoPlay passport login for the Global client.
    ///
    /// The client posts here during account login and then presents the returned <c>access_token</c>
    /// as the <c>token</c> field of <c>MsgCsLogin</c> on the game server. That token is validated
    /// against <c>PlayerSessionManager</c>, so it must be one this server issued — a fabricated
    /// string is rejected with "Invalid or expired token during login".
    ///
    /// Issuing therefore goes through <see cref="IAuthService.EmailLogin"/>, which creates or reuses
    /// a local account and registers a real session.
    ///
    /// Response shape follows the SDK's own <c>UserBean</c>: <c>access_token</c>, <c>xindong_uid</c>,
    /// <c>openId</c>, <c>unfreezeTime</c>. <c>xindong_uid</c> must be numeric — LitJson binds it to
    /// Int64 and throws on a string.
    /// </summary>
    [ApiController]
    public class PassportController(IAuthService authService) : ControllerBase
    {
        /// <summary>Deterministic local account for this offline server.</summary>
        private const string LocalEmail = "local@ntr.local";

        private const string LocalPassword = "ntr-local";

        [HttpPost("/passport/xindong_login")]
        public async Task<IResult> XindongLogin()
        {
            // Shape-only: field names and value kinds, never values.
            await Diagnostics.ConfigsRequestDiagnostics.LogRequestAsync(HttpContext, "passport");

            AutoLoginDto login = authService.EmailLogin(LocalEmail, LocalPassword);
            if (login.Code != 0 || login.Data is null)
            {
                Log.Warning("passport login failed: code={Code} msg={Msg}", login.Code, login.Msg);
                return Results.Json(new { code = login.Code, msg = login.Msg });
            }

            string accessToken = login.Data.AccessToken;
            long uid = login.Data.Uid;

            Log.Information("passport/xindong_login issued a session for uid {Uid}", uid);

            return Results.Json(new
            {
                code = 0,
                msg = "OK",
                data = new
                {
                    access_token = accessToken,
                    xindong_uid = uid,
                    openId = uid.ToString(),
                    unfreezeTime = 0L,
                },
            });
        }
    }
}
