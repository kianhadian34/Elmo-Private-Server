using Microsoft.AspNetCore.Mvc;
using NTRSimulator.Common.Utils;
using NTRSimulator.SDKServer.Models;
using Serilog;

namespace NTRSimulator.SDKServer.Controllers
{
    [ApiController]
    [Route("/zone")]
    public class ZoneController : ControllerBase
    {
        [HttpGet("collect_res")]
        public IResult GetCollectRes(
            [FromQuery] string? version,
            [FromQuery(Name = "game_channel_id")] string? gameChannelId)
        {
            // Contract captured from a successful legitimate Global login (game's own log):
            //   json = {"client_res_v1":".../zone/client_res_v1?type_id=3&version=2.0.3936.0.0&game_channel_id=10001",
            //           "gate_list":".../zone/gatelist?version=2.0.3936.0.0&type_id=3&game_channel_id=10001",
            //           "is_audit":0}
            // The SDK reads `gate_list` and `client_res_v1` out of this dictionary (a missing key throws
            // KeyNotFoundException in GetCollectRes' callback) and hands gate_list to SetGateReqUrl.
            string clientVersion = string.IsNullOrEmpty(version) ? StaticConfig.ClientVersion : version;
            string channel = string.IsNullOrEmpty(gameChannelId) ? "10001" : gameChannelId;

            var data = new
            {
                client_res_v1 = $"{StaticConfig.LocalSdkOrigin}/zone/client_res_v1?type_id=3" +
                                $"&version={clientVersion}&game_channel_id={channel}",
                gate_list = $"{StaticConfig.LocalSdkOrigin}/zone/gatelist?version={clientVersion}" +
                            $"&type_id=3&game_channel_id={channel}",
                is_audit = 0,
            };

            return Results.Json(new { code = 0, msg = "OK", data });
        }

        [HttpGet("gatelist")]
        public IResult GetGatelist()
        {
            GatelistDto gatelist = new()
            {
                Code = 0,
                Msg = "OK",
                Data = [StaticConfig.GameServerAddress],
            };

            return Results.Json(gatelist);
        }

        [HttpGet("client_res_v1")]
        public IResult GetClientResV1(
            [FromQuery(Name = "type_id")] string? typeId,
            [FromQuery] string? version,
            [FromQuery(Name = "game_channel_id")] string? gameChannelId,
            [FromQuery] string? t)
        {
            ClientResV1Dto clientRes = CreateClientResV1();

            // The StaticConfig constants describe the CN build (4.0.5136); this client is 2.0.3936.
            // Advertise its own version and drop the "must update" thresholds, otherwise the client
            // reports "The current client version is outdated" at "Comparing Version Information...".
            if (!string.IsNullOrEmpty(version))
            {
                // Echo the client's own version. This is the configuration the client reached the
                // main menu with: an equal version means no update is pending. Advertising a newer
                // resource version makes the client decide an update is required, hand off to
                // Steam and relaunch unpatched (observed: parent became the Steam copy at 10:44).
                clientRes.Data.ResVersion = version;
                clientRes.Data.AuditResVersion = version;
                clientRes.Data.BinaryVersion = version;
                clientRes.Data.AppVersionCompatible = [version];
                clientRes.Data.MustUpdateVersionClient = "0";
                clientRes.Data.MustUpdateVersionBin = "0";
                clientRes.Data.MustUpdateVersionStc = "0";
                clientRes.Data.PreDownloadResVersion = 0;

                // Real Global table version, read from the official zoneinfo service
                // (gf2-zoneinfo-intl.haoplay.com): StcVersion 1186541. The client's local set is
                // 1181802 and lacks Table/GlobalConfigData.bytes, StorePayData.bytes and
                // GlobalSystemData.bytes, so it must take this version from us.
                clientRes.Data.StcVersion = "1186541";

                // Opt-in only (NTR_LOCAL_CDN=1): point the client's CDN fetches at this server so
                // hot-update requests are observable locally. Off by default so the response keeps
                // the real CDN values.
                if (Environment.GetEnvironmentVariable("NTR_LOCAL_CDN") == "1")
                {
                    clientRes.Data.ResUrlCdn = StaticConfig.LocalSdkOrigin;
                    clientRes.Data.ResUrlOss = StaticConfig.LocalSdkOrigin;
                }
            }

            return Results.Json(clientRes);
        }

        private static ClientResV1Dto CreateClientResV1()
        {
            return new ClientResV1Dto
            {
                Code = 0,
                Msg = "OK",
                Data = new ClientResV1Dto.ClientResV1DataDto
                {
                    AuditResVersion = StaticConfig.AbResourceVersion,
                    ResVersion = StaticConfig.AbResourceVersion,
                    ResUrlCdn = StaticConfig.ResUrlCdn,
                    ResUrlOss = StaticConfig.ResUrlOss,
                    AppUpdateUrl = "https://gf2.sunborngame.com/",
                    StcVersion = StaticConfig.StcVersion,
                    ModifyHotfix = false,
                    AppVersionCompatible = [string.Empty],
                    IsAudit = false,
                    BinaryVersion = StaticConfig.BinaryVersion,
                    MustUpdateVersionClient = StaticConfig.MustUpdateVersionClient,
                    MustUpdateVersionBin = StaticConfig.MustUpdateVersionBin,
                    MustUpdateVersionStc = StaticConfig.MustUpdateVersionStc,
                    IsCloseBattle = 1,
                    PreDownloadResVersion = 0,
                },
            };
        }
    }
}
