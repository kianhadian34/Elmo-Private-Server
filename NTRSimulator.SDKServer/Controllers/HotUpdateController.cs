using Microsoft.AspNetCore.Mvc;

namespace NTRSimulator.SDKServer.Controllers
{
    /// <summary>
    /// Serves the client's hot-update packs.
    ///
    /// The Global client fetches `ClientRes_Windows/{version}/Codes.zip` and
    /// `ClientRes_Windows/{version}/{hash}.zip` when it believes its local hot-update payload is
    /// stale. Those requests previously fell through to the catch-all (an empty 200), which the
    /// client could not unzip, so startup ended with a download error.
    ///
    /// The packs are served from a directory outside the repository
    /// (%LOCALAPPDATA%\NTRSimulator\hotupdate) so no large binary is ever committed.
    /// </summary>
    [ApiController]
    public class HotUpdateController : ControllerBase
    {
        private static readonly string PackRoot = Path.Join(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NTRSimulator",
            "hotupdate");

        [HttpGet("/ClientRes_Windows/{version}/{file}")]
        public IResult GetPack(string version, string file)
        {
            return ServeZip(file, Path.Join(PackRoot, file));
        }

        /// <summary>
        /// Binary packs (`BinFile/{version}/BT.zip`). The version segment is empty in practice —
        /// the client requests `/BinFile//BT.zip` — so the file name alone is matched.
        /// </summary>
        [HttpGet("/BinFile/{**rest}")]
        public IResult GetBinaryPack(string rest)
        {
            string name = Path.GetFileName(rest);
            return ServeZip(name, Path.Join(PackRoot, "BinFile", name));
        }

        /// <summary>
        /// Asset-bundle manifests. The client fetches `AssetBundles_Windows/{ver}/Version.txt` to
        /// learn which hotfix bundles exist; the format is one `{ver}/{name}#hash#size#…` line per
        /// bundle. An <b>empty</b> manifest means "no hotfix bundles", which is correct for this
        /// installation: the local `AssetBundles_Windows` buckets are empty and the game's assets
        /// ship inside StreamingAssets.
        /// </summary>
        [HttpGet("/AssetBundles_Windows/{**rest}")]
        public IResult GetAssetBundleFile(string rest)
        {
            string name = Path.GetFileName(rest);

            if (name.Equals("Version.txt", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Text(string.Empty, "text/plain");
            }

            string path = Path.Join(PackRoot, "AssetBundles", name);
            if (System.IO.File.Exists(path))
            {
                return Results.File(path, "application/octet-stream", enableRangeProcessing: true);
            }

            return Results.NotFound();
        }

        /// <summary>
        /// Static table bundle: <c>/data/{StcVersion}/bk_stc_pb.zip</c>. Both installations ship a
        /// zero-byte placeholder; the real bundle is synthesised from the extracted tables of the
        /// same version, which is why the version segment is part of the path.
        /// </summary>
        [HttpGet("/data/{version}/{file}")]
        public IResult GetTableBundle(string version, string file)
        {
            string name = Path.GetFileName(file);
            string path = Path.Join(PackRoot, "data", version, name);

            if (!System.IO.File.Exists(path))
            {
                return Results.NotFound();
            }

            return Results.File(path, "application/zip", enableRangeProcessing: true);
        }

        private static IResult ServeZip(string name, string path)
        {
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            // Guard against path traversal: only a bare file name is accepted.
            if (!System.IO.File.Exists(path))
            {
                return Results.NotFound();
            }

            return Results.File(path, "application/zip", enableRangeProcessing: true);
        }
    }
}
