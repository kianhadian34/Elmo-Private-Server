using Microsoft.AspNetCore.Mvc;
using ElmoSimulator.Common.Utils;

namespace ElmoSimulator.SDKServer.Controllers
{
    [ApiController]
    [Route("/config")]
    public class ConfigController : ControllerBase
    {
        [HttpPost]
        public IResult PostConfig()
        {
            return Results.Json(CreateConfig());
        }

        [HttpPost("collect_res")]
        public IResult PostCollectRes()
        {
            return Results.Json(CreateConfig());
        }

        /// <summary>
        /// Config document for the channel-scoped path the client actually calls.
        ///
        /// Phase 96 observed the launched client request `POST /configs/10001` and receive an
        /// empty 200 from the catch-all, after which it stopped and made no further request.
        /// The path did not exist. This action reuses the same document as `/config` — no
        /// field, version value or URL is invented for it.
        ///
        /// The response shape for this path is **inferred**, not proven: the client's managed
        /// code and metadata are obfuscated, so the expected contract could not be read out of
        /// the binary and no specification for it exists in the repository. Only a client
        /// attempt can confirm whether this document is what it expects here.
        /// </summary>
        [HttpPost("/configs/{channelId}")]
        public async Task<IResult> PostConfigsByChannel(string channelId)
        {
            // Phase 99 diagnostics: shape only, no values. Remove with the Diagnostics file.
            await Diagnostics.ConfigsRequestDiagnostics.LogRequestAsync(HttpContext, channelId);
            Diagnostics.ConfigsRequestDiagnostics.LogResponse(channelId);

            // Phase 110: the HaoPlay SDK parses this response and sets InterfaceImpl.isInitGetConfigsSuc
            // from it. `data` must be a list of {k, v, update_time} entries — it iterates the list and
            // switches on each key. With `data` as an object the SDK's init failed (OnInitFailed);
            // with this list it reaches "PnSDK - SetLanguage Finished".
            var config = CreateConfig(channelId);
            var entries = new List<ConfigEntry>();
            foreach (var entry in config.Data.OriginConfig)
            {
                entries.Add(new ConfigEntry(entry.K, entry.V, entry.UpdateTime));
            }

            entries.Add(new ConfigEntry("trace_id", config.Data.TraceId, 0));

            // These two were being built in CreateConfig() and then dropped, because only
            // OriginConfig was serialised. The standalone (Mica) client needs them: without a
            // client_res_v1 entry it has no resource version to key its hot-update path on and
            // asks for ClientRes_Windows/0/…, which does not exist anywhere, so the loader fails
            // with "Unknown error occurred during download".
            entries.Add(new ConfigEntry("gate_list", config.Data.GameControl.GateList, 0));
            entries.Add(new ConfigEntry("client_res_v1", config.Data.GameControl.ClientResV1, 0));

            // The client builds its hot-update download path as ClientRes_Windows/{CodeResVersion}/…
            // Without this key it uses 0 and re-downloads packs it already has. The value must be the
            // directory name the client actually has on disk (2.0.3936 for the HaoPlay build,
            // 2.7.4330 for the standalone one), so it is configurable rather than hard-coded.
            entries.Add(new ConfigEntry("CodeResVersion", StaticConfig.CodeResVersion, 0));

            return Results.Json(new { code = config.Code, msg = config.Msg, data = entries });
        }

        private sealed record ConfigEntry(
            [property: System.Text.Json.Serialization.JsonPropertyName("k")] string K,
            [property: System.Text.Json.Serialization.JsonPropertyName("v")] string V,
            [property: System.Text.Json.Serialization.JsonPropertyName("update_time")] long UpdateTime);

        private static Models.ConfigDto CreateConfig(string channelId = "5")
        {
            return new Models.ConfigDto
            {
                Code = 0,
                Msg = "OK",
                Data = new Models.ConfigDto.DataDto
                {
                    GameControl = new Models.ConfigDto.GameControlDto
                    {
                        IsAudit = 0,
                        GateList = $"{StaticConfig.LocalSdkOrigin}/zone/gatelist?version={StaticConfig.ClientVersion}&type_id=3&game_channel_id={channelId}",
                        ClientResV1 = $"{StaticConfig.LocalSdkOrigin}/zone/client_res_v1?type_id=3&version={StaticConfig.ClientVersion}&game_channel_id={channelId}",
                    },
                    GameResource = new Models.ConfigDto.GameResourceDto
                    {
                        BannerUrl = "https://gf2-zoneinfo.sunborngame.com/banner",
                        BbsWebUrl = "https://gf2-bbs.exiliumgf.com/release",
                        FlexibleConfigUrl = "https://gf2-zoneinfo.sunborngame.com/flexible_config",
                        GachaRecordUrl = "https://gf2-gacha-record.sunborngame.com/list",
                        GameWeatherApi = "https://gf2-gameweather-api.sunborngame.com/weather",
                        H5LevasitupApiUrl = "https://gf2-h5levasitup-api.sunborngame.com/client/remain_cnt",
                        H5LevasitupWebUrl = "https://gf2.sunborngame.com/lydrlyd/",
                        LotteryH5WebUrl = "https://gf2.sunborngame.com/HHZZRaffle/",
                        MicaH5ElmoRebuildApiUrl = "https://gf2-h5elmorebuild-api.sunborngame.com/client/lottery/remain_cnt",
                        MicaH5ElmoRebuildWebUrl = "https://gf2.sunborngame.com/amhfbdzz/cn/",
                        NoticeAddr = "https://gf2-zoneinfo.sunborngame.com/gf2/game_notice_list",
                        NoticeHtmlAddr = string.Empty,
                        NoticeWebUrl = "https://gf2-gamenotice.sunborngame.com",
                        PosterAddr = "https://gf2-zoneinfo.sunborngame.com/gf2/poster",
                        RaffleApiUrl = "https://gf2-h52ndanngacha-api.sunborngame.com",
                        RaffleWebUrl = "https://gf2.sunborngame.com/yearendharvest",
                        ReflowApiUrl = "https://gf2-h5back-api.sunborngame.com/game_get_info",
                        ReflowWebUrl = "https://gf2.sunborngame.com/hgbsjlr/cn/",
                        ReportDataUrl = "https://gf2-report-data.sunborngame.com/upload_file",
                        ReviewWebUrl = "https://gf2.sunborngame.com/amhfyj/",
                        SkinBargainWebUrl = "https://gf2.sunborngame.com/npzdjq/",
                        WorldRankUrl = "https://gf2-gameworldrank-api.sunborngame.com/activity/rank",
                        WxgRetentionWebUrl = "https://gf2.sunborngame.com/zfxzs/",
                    },
                    InitParam = new Models.ConfigDto.InitParamDto
                    {
                        AdvertisementReportUrl = "https://ad.com",
                        CustomerServiceUrl = "https://gf2-css.sunborngame.com",
                        FcmUrl = "https://gf2-cn-fcm.sunborngame.com",
                        GameName = "少女前线2：追放",
                        LoginUrl = StaticConfig.LocalSdkOrigin,
                        OssUrl = "https://gf2.oss-cn-beijing.aliyuncs.com",
                        PayUrl = "https://gf2-zonepay.sunborngame.com",
                        RegisterUrl = "https://gf2-cn-plateuser.sunborngame.com",
                    },
                    OriginConfig =
                    [
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "real_switch",
                            V = "1",
                            UpdateTime = 1634124083,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "pay_qq",
                            V = "若支付遇到问题，指挥官可联系工作人员QQ：2885857717。",
                            UpdateTime = 1715676588,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "anti_addiction_switch",
                            V = "1",
                            UpdateTime = 1634125987,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "graphic_verify_html_url",
                            V = "https://gf2-cn.cdn.sunborngame.com/website/sdk_slide/index.html",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "agreement_version",
                            V = "0",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "third_party_info_share_list",
                            V = "https://gf2-cn.cdn.sunborngame.com/website/user_agreement/qa_third_party_info_share_list.html",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "personal_info_collection_list",
                            V = "https://gf2-cn.cdn.sunborngame.com/website/user_agreement/qa_personal_info_collection_list.html",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "children_privacy",
                            V = "https://gf2-cn.cdn.sunborngame.com/website/user_agreement/userChildCon.html",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "notice",
                            V = string.Empty,
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "delete_protocol",
                            V = "https://plateuser.sunborngame.com/agreement/delete_protocol",
                            UpdateTime = 0,
                        },
                        new Models.ConfigDto.ConfigDataDto
                        {
                            K = "delete_notice",
                            V = "<p class=MsoNormal><span lang=EN-US>1.</span><span style='font-family:宋体'>请在安全和常用的网络、设备环境下操作。</span></p><p class=MsoNormal><span lang=EN-US>2.</span><span style='font-family:宋体'>如果账号下有未使用的虚拟货币或付费服务，注销成功后将随账号一同被清空，且您在散爆网络下的所有游戏账号信息均会注销，请谨慎操作。</span></p><p class=MsoNormal><span lang=EN-US>3.</span><span style='font-family:宋体'>请您仔细阅读《<b>注销协议</b>》，注销完成后账号将无法恢复，请谨慎选择并操作。</span></p>",
                            UpdateTime = 0,
                        },
                    ],
                    TraceId = CreateTraceId(),
                },
            };
        }

        private static string CreateTraceId()
        {
            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Span<char> suffix = stackalloc char[6];
            const string chars = "abcdefghijklmnopqrstuvwxyz";
            for (int i = 0; i < suffix.Length; i++)
            {
                suffix[i] = chars[Random.Shared.Next(chars.Length)];
            }

            return $"{timestamp}_{new string(suffix)}";
        }
    }
}
