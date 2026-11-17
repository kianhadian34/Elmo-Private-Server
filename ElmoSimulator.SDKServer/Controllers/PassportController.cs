using Microsoft.AspNetCore.Mvc;

using ElmoSimulator.SDKServer.Models;
using ElmoSimulator.SDKServer.Services;

using Serilog;

namespace ElmoSimulator.SDKServer.Controllers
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

        /// <summary>
        /// Session refresh used after a successful <c>mail_login</c>.
        /// </summary>
        /// <remarks>
        /// Observed behaviour: once the client holds a stored token it retries <c>auto_login</c> on
        /// every start (three attempts in the captured run) instead of showing the credential form
        /// again. Without this route the request fell through to the catch-all, which answers 200
        /// with no session data, and the client reports "Could not connect to the server" — a
        /// misleading message for what is really a missing endpoint.
        /// </remarks>
        [HttpPost("/passport/auto_login")]
        public async Task<IResult> AutoLogin()
        {
            await Diagnostics.ConfigsRequestDiagnostics.LogRequestAsync(HttpContext, "auto_login");

            AutoLoginDto login = authService.EmailLogin(LocalEmail, LocalPassword);
            if (login.Code != 0 || login.Data is null)
            {
                Log.Warning("auto_login failed: code={Code} msg={Msg}", login.Code, login.Msg);
                return Results.Json(new { code = login.Code, msg = login.Msg });
            }

            Log.Information("passport/auto_login resumed a session for uid {Uid}", login.Data.Uid);

            return Results.Json(SessionEnvelope(login));
        }

        /// <summary>
        /// Shared success envelope. Alias field names are emitted because the accepted contract for
        /// this channel has not been read from the client yet; numeric ids stay numeric because
        /// LitJson binds them to Int64 and throws on a string.
        /// </summary>
        private static object SessionEnvelope(AutoLoginDto login)
        {
            string accessToken = login.Data!.AccessToken;
            long uid = login.Data.Uid;

            return new
            {
                code = 0,
                msg = "OK",
                data = new
                {
                    access_token = accessToken,
                    refresh_token = accessToken,
                    uid,
                    user_id = uid,
                    xindong_uid = uid,
                    open_id = uid.ToString(),
                    openId = uid.ToString(),
                    expires_in = 86400,
                    expire_time = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds(),
                    unfreezeTime = 0L,
                    is_new_user = false,
                    need_verify = false,
                },
            };
        }

        /// <summary>
        /// Sunborn ID e-mail login, used by the standalone Global (Mica) client.
        /// </summary>
        /// <remarks>
        /// Discovered by observation: submitting the in-game Sunborn ID form posts here. The form is
        /// native Unity UI, not a web view — the request arrives through the same hooked stack as the
        /// zone calls, which is why the host rewrite catches it.
        ///
        /// The accepted field names are not yet known, so the reply carries several aliases for the
        /// same value. Numeric ids are emitted as numbers because LitJson binds them to Int64 and
        /// throws on a string (that exact failure cost us the HaoPlay login).
        ///
        /// Never log credentials: the diagnostic below records field names and value kinds only.
        /// </remarks>
        [HttpPost("/passport/mail_login")]
        public async Task<IResult> MailLogin()
        {
            await Diagnostics.ConfigsRequestDiagnostics.LogRequestAsync(HttpContext, "mail_login");

            AutoLoginDto login = authService.EmailLogin(LocalEmail, LocalPassword);
            if (login.Code != 0 || login.Data is null)
            {
                Log.Warning("mail_login failed: code={Code} msg={Msg}", login.Code, login.Msg);
                return Results.Json(new { code = login.Code, msg = login.Msg });
            }

            long uid = login.Data.Uid;

            Log.Information("passport/mail_login issued a session for uid {Uid}", uid);

            return Results.Json(SessionEnvelope(login));
        }
    }
}
