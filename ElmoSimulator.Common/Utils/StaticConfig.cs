namespace ElmoSimulator.Common.Utils
{
    public static class StaticConfig
    {
        public const string GameServerHost = "127.0.0.1";

        public const int GameServerPort = 7001;

        public static string GameServerAddress => $"{GameServerHost}:{GameServerPort}";

        /// <summary>
        /// Origin of this server's own SDK endpoints, as the client reaches it.
        ///
        /// The client's SDK base URL is rewritten to this host by the patcher, and the
        /// server certificate carries SAN IP:127.0.0.1, so any SDK URL handed back to the
        /// client must use this origin. Returning publisher URLs here would send the client
        /// straight past this server and out to the real service.
        /// </summary>
        public static string LocalSdkOrigin => $"https://{GameServerHost}";

        public static string ResourceDir = Path.Join(Path.GetDirectoryName(AppContext.BaseDirectory), "Resources");

        public static string PcapDir = Path.Join(ResourceDir, "Packets");

        // P557: the defaults describe the build this release ships for — standalone Global 3.0.5400 —
        // instead of the CN 4.0.5136 build the server was first written for. run-server.cmd overrides all of
        // them from the client (P545), so these only matter on a bare run — which is exactly when a CN
        // version and the CN CDN were the wrong answer.

        public static string ClientVersion =>
            Environment.GetEnvironmentVariable("ELMO_CLIENT_VERSION") ?? "3.0.5400.0.0";

        public static string AbResourceVersion =>
            Environment.GetEnvironmentVariable("ELMO_RES_VERSION") ?? "3.0.5400.15383.29578";

        /// <summary>
        /// Resource version advertised by <c>/zone/client_res_v1</c>. Empty means "echo the
        /// client's own version", which is what the HaoPlay build needs.
        /// </summary>
        /// <remarks>
        /// The client derives its resource bucket from the <b>last</b> dotted segment: the official
        /// standalone value <c>2.7.4330.14886.28279</c> yields bucket <c>28279</c>. Echoing the
        /// client's own <c>2.7.4330.0.0</c> yields bucket <c>0</c>, which exists nowhere, so the
        /// pack download fails with "Unknown error occurred during download".
        /// </remarks>
        public static string ResVersionOverride =>
            Environment.GetEnvironmentVariable("ELMO_RES_VERSION") ?? string.Empty;

        public static string BinaryVersion =>
            Environment.GetEnvironmentVariable("ELMO_BINARY_VERSION") ?? "3.0.5400.3378";

        /// <summary>
        /// "Must update to" thresholds advertised to the client. Empty means "0" (no update
        /// required), which is what the echoed HaoPlay configuration uses.
        /// </summary>
        public static string MustUpdateClientOverride =>
            Environment.GetEnvironmentVariable("ELMO_MUST_UPDATE_CLIENT") ?? string.Empty;

        public static string MustUpdateBinOverride =>
            Environment.GetEnvironmentVariable("ELMO_MUST_UPDATE_BIN") ?? string.Empty;

        public static string MustUpdateStcOverride =>
            Environment.GetEnvironmentVariable("ELMO_MUST_UPDATE_STC") ?? string.Empty;

        public static string GameClientVersion =>
            Environment.GetEnvironmentVariable("ELMO_GAME_CLIENT_VERSION") ?? "3.0.5400";

        /// <summary>
        /// The table set to load. `ELMO_STC_VERSION` wins; otherwise the set already on disk decides, so a bare
        /// `ElmoSimulator.exe` run cannot delete a good 218 MB table directory because it fell back to a stale
        /// default (P554: the old fallback was `1152911`, and a run without the variable wiped 1229935).
        /// </summary>
        public static string StcVersion =>
            Environment.GetEnvironmentVariable("ELMO_STC_VERSION") ?? "1229935";

        /// <summary>Directory name of the client's local <c>ClientRes_Windows</c> pack set.</summary>
        public static string CodeResVersion =>
            Environment.GetEnvironmentVariable("ELMO_CODE_RES_VERSION") ?? "3.0.5400";

        /// <summary>
        /// "Now" for the game clock, in Unix <b>seconds</b>.
        ///
        /// <c>SC_Sync.timestamp</c> is seconds: the client stores it verbatim as
        /// <c>GF2AccountLoginTS</c> and renders the login date from it.
        ///
        /// The clock does more than display a date — it selects the **banner rotation**. The client carries
        /// the whole shipped schedule (every banner the build knows, past and future); the entries whose
        /// window contains this value are the ones the Procurement screen lists. That is why a clock pinned
        /// to 2026-05-23 showed Phaetusa/Alva/Dushevnaya while the live service shows Mityl/Liushih on the
        /// identical client (docs Phase 146).
        ///
        /// Default: follow the host clock, so the rotation matches the real service. <c>ELMO_SERVER_TIME</c>
        /// overrides it, which is how a specific rotation can be pinned on purpose.
        ///
        /// Seconds, never milliseconds: sending milliseconds — the previous heartbeat behaviour — advanced
        /// the client's clock by a factor of ~1000 and closed every window at once.
        /// </summary>
        public static long ServerTimeUnix =>
            long.TryParse(Environment.GetEnvironmentVariable("ELMO_SERVER_TIME"), out long pinned) && pinned > 0
                ? pinned
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public static string ResUrlCdn =>
            Environment.GetEnvironmentVariable("ELMO_RES_CDN")
            ?? "https://gf2-us-cdn.sunborngame.com/prod";

        public static string ResUrlOss =>
            Environment.GetEnvironmentVariable("ELMO_RES_OSS")
            ?? "https://gf2-us-cdn.sunborngame.com/prod";

        public static string StcTableZipUrl => $"{ResUrlCdn}/data/{StcVersion}/bk_stc_pb.zip";

        public const string MustUpdateVersionClient = "13407.25794";

        public const string MustUpdateVersionBin = "2825";

        public const string MustUpdateVersionStc = "1128281";

        public const int GameNoticeListVersion = 1001;
    }
}
