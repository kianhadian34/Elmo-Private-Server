using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace ElmoSimulator.SDKServer.Controllers
{
    [ApiController]
    [Route("/")]
    public class SDKController : ControllerBase
    {
        /// <summary>
        /// Resource paths the client downloads when its hot-update payload looks stale. This server
        /// does not mirror the CDN, so they must answer <b>404</b>, not an empty 200: the client
        /// treats a missing pack as "nothing to update" and continues, but a zero-byte 200 makes it
        /// try to decompress an empty archive and stall at "Decompressing Resources 0.00%".
        /// </summary>
        private static readonly string[] ResourcePrefixes =
        [
            "BinFile/",
            "AssetBundles_Windows/",
            "ClientRes_Windows/",
        ];

        private static bool IsResourcePath(string path) =>
            ResourcePrefixes.Any(p => path.TrimStart('/').StartsWith(p, StringComparison.OrdinalIgnoreCase));

        [HttpGet("{*catchAll}")]
        public IResult CatchAllGet(string catchAll)
        {
            Log.Information($"HttpGet: {catchAll}");
            return IsResourcePath(catchAll) ? Results.NotFound() : Results.Empty;
        }

        [HttpPost("{*catchAll}")]
        public IResult CatchAllPost(string catchAll)
        {
            Log.Information($"HttpPost: {catchAll}");
            return IsResourcePath(catchAll) ? Results.NotFound() : Results.Empty;
        }
    }
}

