using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;

namespace ElmoSimulator.Setup;

/// <summary>
/// A private PostgreSQL that the setup installs itself, when the machine has none.
///
/// It uses the official portable binaries (no Windows service, no elevation, no UAC) and lives under
/// %LOCALAPPDATA%\ElmoSimulator\postgres, so the whole thing is user-scoped: initdb here, pg_ctl here,
/// delete the folder to remove it. That is also why the database is reachable only from 127.0.0.1 and
/// uses trust auth — there is no password to store or leak.
/// </summary>
public static class PostgresPortable
{
    public const string ZipFileName = "postgresql-16.15-server-only.zip";
    public const string DownloadUrl = "https://get.enterprisedb.com/postgresql/" + ZipFileName;

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElmoSimulator", "postgres");

    public static string BinRoot => Path.Combine(Root, "pgsql");
    public static string DataDir => Path.Combine(Root, "data");
    public static string PsqlPath => Path.Combine(BinRoot, "bin", "psql.exe");
    private static string ZipPath => Path.Combine(Root, "pg16-binaries.zip");

    public static bool IsInstalled =>
        File.Exists(Path.Combine(BinRoot, "bin", "pg_ctl.exe")) &&
        Directory.Exists(Path.Combine(DataDir, "base"));

    public sealed record Progress(string Phase, double Fraction, string Detail);

    /// <summary>
    /// The zip shipped inside the release (payload\PostgreSQL\…). When it is there, nothing is
    /// downloaded — which is the intended experience: the installer already carries everything.
    /// </summary>
    public static string? BundledZip => FindBundledZip();

    private static string? FindBundledZip()
    {
        // The apps live in app\Setup and app\Client, so payload\ sits above them. Walk up until a
        // payload folder appears instead of assuming the exe's own directory.
        string baseDirectory = AppContext.BaseDirectory;
        for (int level = 0; level < 4; level++)
        {
            if (Directory.Exists(Path.Combine(baseDirectory, "payload", "PostgreSQL"))) break;
            DirectoryInfo? parent = Directory.GetParent(baseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            if (parent is null) break;
            baseDirectory = parent.FullName + Path.DirectorySeparatorChar;
        }

        string payload = Path.Combine(baseDirectory, "payload", "PostgreSQL");

        foreach (string candidate in new[]
                 {
                     Path.Combine(payload, ZipFileName),
                     Path.Combine(baseDirectory, "PostgreSQL", ZipFileName),
                     Path.Combine(baseDirectory, ZipFileName),
                 })
        {
            if (File.Exists(candidate) && new FileInfo(candidate).Length > 20_000_000) return candidate;
        }

        if (Directory.Exists(payload))
        {
            foreach (string file in Directory.GetFiles(payload, "*.zip"))
                if (new FileInfo(file).Length > 20_000_000) return file;
        }

        return null;
    }

    /// <summary>Download → extract → initdb. Safe to re-run: each step is skipped if already done.</summary>
    public static async Task InstallAsync(IProgress<Progress> progress, CancellationToken cancellation)
    {
        Directory.CreateDirectory(Root);

        bool binaries = File.Exists(Path.Combine(BinRoot, "bin", "pg_ctl.exe"));
        if (!binaries)
        {
            string? bundled = FindBundledZip();
            string archive;

            if (bundled is not null)
            {
                archive = bundled;
                progress.Report(new Progress("extracting", 0, "unpacking the bundled PostgreSQL…"));
            }
            else
            {
                if (!File.Exists(ZipPath) || new FileInfo(ZipPath).Length < 100_000_000)
                    await DownloadAsync(progress, cancellation);

                archive = ZipPath;
                progress.Report(new Progress("extracting", 0, "unpacking PostgreSQL…"));
            }

            Extract(archive, progress, cancellation);

            if (archive == ZipPath)
            {
                try { File.Delete(ZipPath); } catch { /* locked; harmless */ }
            }
        }

        progress.Report(new Progress("initialising", 0.97, "creating the database cluster…"));
        (bool ok, string message) = InitCluster();
        if (!ok) throw new InvalidOperationException(message);

        progress.Report(new Progress("done", 1, "PostgreSQL is ready"));
    }

    private static async Task DownloadAsync(IProgress<Progress> progress, CancellationToken cancellation)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using HttpResponseMessage response =
            await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellation);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? 332_000_000;
        string temp = ZipPath + ".part";

        await using (Stream source = await response.Content.ReadAsStreamAsync(cancellation))
        await using (var target = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
        {
            byte[] buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellation);
                done += read;
                progress.Report(new Progress(
                    "downloading",
                    total > 0 ? (double)done / total : 0,
                    $"{done / 1048576} of {total / 1048576} MB"));
            }

            if (total > 0 && done != total)
                throw new IOException($"download stopped at {done} of {total} bytes");
        }

        File.Move(temp, ZipPath, overwrite: true);
    }

    private static void Extract(string archivePath, IProgress<Progress> progress, CancellationToken cancellation)
    {
        string root = Path.GetFullPath(Root + Path.DirectorySeparatorChar);
        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        int total = archive.Entries.Count;
        int done = 0;

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();

            string target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"zip entry escapes the install folder: {entry.FullName}");

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }

            if (++done % 40 == 0 || done == total)
                progress.Report(new Progress("extracting", (double)done / total, $"{done} of {total} files"));
        }
    }

    private static (bool Ok, string Message) InitCluster(string superUser = "postgres")
    {
        if (Directory.Exists(DataDir) && Directory.EnumerateFileSystemEntries(DataDir).Any())
            return (true, "cluster already exists");

        var info = new ProcessStartInfo(Path.Combine(BinRoot, "bin", "initdb.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in new[] { "-D", DataDir, "-U", superUser, "-A", "trust", "-E", "UTF8", "--locale=C" })
            info.ArgumentList.Add(argument);
        info.Environment["PGCLIENTENCODING"] = "UTF8";

        using Process process = Process.Start(info)!;
        var collected = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(240_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* gone */ }
            return (false, "initdb did not finish within four minutes");
        }

        try
        {
            process.CancelOutputRead();
            process.CancelErrorRead();
        }
        catch
        {
            // The pipe is already gone.
        }

        lock (collected)
            return process.ExitCode == 0 ? (true, "cluster created") : (false, collected.ToString().Trim());
    }

    /// <summary>5432 when free, otherwise the next free port — a machine may already run PostgreSQL.</summary>
    /// <summary>
    /// The EDB "binaries" archive carries pgAdmin 4 (683 MB unpacked) and StackBuilder. We use psql,
    /// initdb, pg_ctl, pg_dump and the server itself, so the release ships bin/, lib/ and share/ only.
    /// </summary>
    public static (int Entries, long Bytes) PruneArchive(string source, string destination, Action<string> log)
    {
        string[] keep = { "pgsql/bin/", "pgsql/lib/", "pgsql/share/" };
        int entries = 0;
        long bytes = 0;

        using (ZipArchive input = ZipFile.OpenRead(source))
        {
            if (File.Exists(destination)) File.Delete(destination);
            using ZipArchive output = ZipFile.Open(destination, ZipArchiveMode.Create);

            foreach (ZipArchiveEntry entry in input.Entries)
            {
                string name = entry.FullName;   // EDB archives use forward slashes
                if (entry.Name.Length == 0) continue;
                if (!keep.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) continue;

                ZipArchiveEntry created = output.CreateEntry(name, CompressionLevel.SmallestSize);
                using Stream from = entry.Open();
                using Stream to = created.Open();
                from.CopyTo(to);
                entries++;
                bytes += entry.Length;
            }
        }

        log($"pruned {Path.GetFileName(source)} -> {Path.GetFileName(destination)}: {entries} entries, {bytes / 1048576} MB unpacked");
        return (entries, bytes);
    }

    public static int PickPort()
    {
        foreach (int port in new[] { 5432, 5433, 5434, 5435 })
            if (InstallerService.PortIsFree(port)) return port;

        return 5433;
    }

    /// <summary>Stop the private cluster if it is running.</summary>
    public static (bool Ok, string Message) Stop()
    {
        if (!IsInstalled) return (true, "not installed");

        (int code, _) = Run(Path.Combine(BinRoot, "bin", "pg_ctl.exe"), new[] { "-D", DataDir, "stop", "-m", "fast" });
        return code == 0 ? (true, "stopped") : (false, "stop failed");
    }

    public static (bool Ok, string Message) EnsureRunning(int port)
    {
        if (!IsInstalled) return (false, "PostgreSQL is not installed");

        (int statusCode, _) = Run(Path.Combine(BinRoot, "bin", "pg_ctl.exe"), new[] { "-D", DataDir, "status" });
        if (statusCode == 0) return (true, "already running");

        string log = Path.Combine(Root, "postgres.log");
        (int startCode, string output) = Run(Path.Combine(BinRoot, "bin", "pg_ctl.exe"),
            new[] { "-D", DataDir, "-l", log, "-o", $"-p {port} -c listen_addresses=127.0.0.1", "-w", "start" });

        return startCode == 0 ? (true, $"started on port {port}") : (false, output);
    }

    private static (int ExitCode, string Output) Run(string exe, string[] arguments)
    {
        var info = new ProcessStartInfo(exe)
        {
            // P544: never inherit the caller's working directory. `pg_ctl start` hands its CWD to the
            // postmaster, and a process's working directory holds a handle that blocks deletion of that
            // folder for as long as the process lives — which is why an extracted release could not be
            // deleted even after the server was stopped: the private PostgreSQL was still running out of it.
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);

        var collected = new StringBuilder();
        using Process process = Process.Start(info)!;
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // WaitForExit(timeout) returns when *this* process exits. `pg_ctl start` leaves the postmaster
        // holding the redirected pipes, so waiting for the streams to close (ReadToEnd/.Result) would
        // never return — read what has arrived, then cancel the readers.
        if (!process.WaitForExit(90_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* gone */ }
            return (-1, "timed out");
        }

        try
        {
            process.CancelOutputRead();
            process.CancelErrorRead();
        }
        catch
        {
            // The pipe is already gone.
        }

        lock (collected) return (process.ExitCode, collected.ToString().Trim());
    }
}
