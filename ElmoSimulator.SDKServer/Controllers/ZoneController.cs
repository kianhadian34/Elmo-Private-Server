using Microsoft.AspNetCore.Mvc;
using ElmoSimulator.Common.Utils;
using ElmoSimulator.SDKServer.Models;
using Serilog;

namespace ElmoSimulator.SDKServer.Controllers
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
                // ResVersion is not cosmetic. The client derives its resource bucket from the LAST
                // dotted segment: the official standalone value 2.7.4330.14886.28279 gives bucket
                // "28279", while echoing the client's own 2.7.4330.0.0 gives bucket "0", which
                // exists nowhere — the pack download then fails with "Unknown error occurred
                // during download" while still reporting 0.00MB/0.00MB.
                //
                // With no override we keep echoing the client version, which is the configuration
                // the HaoPlay build reached the main menu with (an equal version means no update is
                // pending; advertising a newer one makes it hand off to Steam and relaunch
                // unpatched). The standalone build supplies the official value instead.
                var resOverride = StaticConfig.ResVersionOverride;
                var mirroring = !string.IsNullOrEmpty(resOverride);
                var resVersion = mirroring ? resOverride : version;

                clientRes.Data.ResVersion = resVersion;
                clientRes.Data.AuditResVersion = resVersion;
                clientRes.Data.BinaryVersion = mirroring ? StaticConfig.BinaryVersion : version;
                clientRes.Data.AppVersionCompatible = [version];

                // "0" means "no update required" for the echoed case. When mirroring the official
                // service we report the client's real installed values, which also means "current".
                clientRes.Data.MustUpdateVersionClient =
                    mirroring ? StaticConfig.MustUpdateClientOverride : "0";
                clientRes.Data.MustUpdateVersionBin =
                    mirroring ? StaticConfig.MustUpdateBinOverride : "0";
                clientRes.Data.MustUpdateVersionStc =
                    mirroring ? StaticConfig.MustUpdateStcOverride : "0";
                clientRes.Data.PreDownloadResVersion = 0;

                // Table version comes from StaticConfig (overridable via ELMO_STC_VERSION).
                // For the standalone Global client the official value is 1186541, read from
                // gf2-zoneinfo-us.sunborngame.com. Its local set is 1181802 and lacks
                // Table/GlobalConfigData.bytes, StorePayData.bytes and GlobalSystemData.bytes.
                clientRes.Data.StcVersion = StaticConfig.StcVersion;

                // Opt-in only (ELMO_LOCAL_CDN=1): point the client's CDN fetches at this server so
                // hot-update requests are observable locally. Off by default so the response keeps
                // the real CDN values.
                if (Environment.GetEnvironmentVariable("ELMO_LOCAL_CDN") == "1")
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
