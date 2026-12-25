using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ElmoSimulator.Setup;

/// <summary>One game installation the setup can target.</summary>
public sealed record GameInstall(
    string Path,
    string Source,
    string? BuildId,
    string Version,
    bool Supported,
    string Detail,
    string? TableVersion = null);

/// <summary>
/// Everything the setup does, with no UI dependency: discovery, validation, certificate, database,
/// payload deployment, configuration and process control. The wizard is a thin shell over this.
/// </summary>
public sealed class InstallerService
{
    public const string ServerExe = "ElmoSimulator.exe";
    public const string PatcherDll = "goon.dll";
    public const string LauncherExe = "launcher.exe";

    public string InstallRoot { get; }
    public string PayloadRoot { get; }

    public InstallerService(string? installRoot = null, string? payloadRoot = null)
    {
        // Release layout:
        //   ElmoSimulator.Setup.exe      (this app, at the release root)
        //   Server\                      (published server: ElmoSimulator.exe + appsettings.json)
        //   payload\Patcher\             (goon.dll + launcher.exe to deploy next to the game)
        // In a development tree the setup runs from its own bin folder; it then uses that folder.
        // Release layout (the exes live out of sight, in app\Setup and app\Client):
        //   ElmoSimulator.exe   launcher
        //   app\Setup\         installer
        //   app\Client\        control panel
        //   Server\  payload\  Resources\   shared data
        // Walk up from the exe until the release root is found; a dev tree has none of these and stays as is.
        string baseDir = AppContext.BaseDirectory;
        string root = baseDir;
        for (int level = 0; level < 4; level++)
        {
            if (Directory.Exists(Path.Combine(root, "Server")) || Directory.Exists(Path.Combine(root, "payload"))) break;
            DirectoryInfo? parent = Directory.GetParent(root.TrimEnd(Path.DirectorySeparatorChar));
            if (parent is null) break;
            root = parent.FullName + Path.DirectorySeparatorChar;
        }

        InstallRoot = installRoot ?? (Directory.Exists(Path.Combine(root, "Server")) ? Path.Combine(root, "Server") : baseDir);
        PayloadRoot = payloadRoot ?? (Directory.Exists(Path.Combine(root, "payload")) ? Path.Combine(root, "payload") : Path.Combine(InstallRoot, "payload"));
    }

    // ---- discovery -----------------------------------------------------------------------

    /// <summary>
    /// Targeted discovery at wizard start — no filesystem walk. Sources, in order:
    /// a running client's image path, the Steam root + every library in libraryfolders.vdf, and
    /// Windows' own uninstall registry (both the Steam copy and the Darkwinter launcher register
    /// there). Portable copies the registries do not know about come from ScanDrives or Browse.
    /// </summary>
    public IReadOnlyList<GameInstall> Discover()
    {
        var candidates = new List<(string Path, string Source)>();

        // 0. The folder chosen last time. A copied install has no registry or Steam trace at all,
        //    so the remembered choice is the only automatic source that can find it.
        if (LoadLastFolder() is { Length: > 0 } last)
            candidates.Add((last, "last used"));

        // 1. A running client says exactly where it is.
        foreach (Process process in Process.GetProcessesByName("GF2_Exilium"))
        {
            try
            {
                string? image = process.MainModule?.FileName;
                if (!string.IsNullOrEmpty(image) && Path.GetDirectoryName(image) is { } dir)
                    candidates.Add((dir, "running client"));
            }
            catch
            {
                // Another user's process: no access. Not an error.
            }
        }

        // 2. Steam: the install root from the registry, then every library folder.
        foreach (string library in SteamLibraryRoots())
            candidates.Add((Path.Combine(library, "steamapps", "common", "EXILIUM"), $"Steam library ({library})"));

        // 3. Windows' application registry: the Steam copy has InstallLocation, the Darkwinter
        //    launcher registers DisplayIcon = ...\PCLauncher.exe (the game is one level down).
        foreach ((string name, string location, string icon) in UninstallEntries())
        {
            if (!string.IsNullOrWhiteSpace(location))
            {
                candidates.Add((location, $"uninstall entry: {name}"));
                candidates.Add((Path.Combine(location, "GF2 Game"), $"uninstall entry: {name}"));
            }

            string iconPath = icon.Split(',')[0].Trim();
            if (!string.IsNullOrWhiteSpace(iconPath) && Path.GetDirectoryName(iconPath) is { Length: > 0 } iconDir)
            {
                candidates.Add((iconDir, $"uninstall icon: {name}"));
                candidates.Add((Path.Combine(iconDir, "GF2 Game"), $"uninstall icon: {name}"));
            }
        }

        return DedupeAndInspect(candidates);
    }

    /// <summary>
    /// Explicit bounded search for portable copies the registry does not know about. Checks the
    /// usual layouts at the drive root and one level down — no recursive walk.
    /// </summary>
    public IReadOnlyList<GameInstall> ScanDrives(Action<string>? log = null)
    {
        var candidates = new List<(string Path, string Source)>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;

            string root = drive.RootDirectory.FullName;
            candidates.Add((root, $"drive scan {root}"));
            candidates.Add((Path.Combine(root, "GF2Exilium", "GF2 Game"), $"drive scan {root}"));
            candidates.Add((Path.Combine(root, "Exilium Standalone Global", "GF2Exilium", "GF2 Game"), $"drive scan {root}"));

            // Two levels down is where a copied install actually lives: D:\Games\<copy> or
            // D:\Games\Exilium\<copy>. Directories only — no file enumeration.
            foreach (string top in SafeDirectories(root))
            {
                if (IsNoise(top)) continue;
                candidates.Add((top, $"drive scan {root}"));
                candidates.Add((Path.Combine(top, "GF2 Game"), $"drive scan {root}"));
                candidates.Add((Path.Combine(top, "GF2Exilium", "GF2 Game"), $"drive scan {root}"));

                foreach (string second in SafeDirectories(top))
                {
                    if (IsNoise(second)) continue;
                    candidates.Add((second, $"drive scan {root}"));
                    candidates.Add((Path.Combine(second, "GF2 Game"), $"drive scan {root}"));
                    candidates.Add((Path.Combine(second, "GF2Exilium", "GF2 Game"), $"drive scan {root}"));
                }
            }

            log?.Invoke($"scanned {root}");
        }

        return DedupeAndInspect(candidates);
    }

    /// <summary>Directories that never hold a game copy and can make a bounded scan slow or noisy.</summary>
    private static bool IsNoise(string path)
    {
        string name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return name.Equals("Windows", StringComparison.OrdinalIgnoreCase)
               || name.Equals("ProgramData", StringComparison.OrdinalIgnoreCase)
               || name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
               || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
               || name.Equals("AppData", StringComparison.OrdinalIgnoreCase)
               || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
               || name.Equals(".git", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Turn whatever the user pointed at into the real game folder. Accepts the game folder itself, a
    /// folder above it (Darkwinter: "GF2Exilium" or "Exilium Standalone Global"), a folder inside it, or
    /// the exe. Bounded to three levels up and three down — no filesystem walk.
    /// </summary>
    public static (GameInstall? Install, string Message) ResolvePicked(string picked)
    {
        if (string.IsNullOrWhiteSpace(picked)) return (null, "No folder was selected.");

        string start = Path.GetFullPath(picked);
        if (File.Exists(start)) start = Path.GetDirectoryName(start)!;
        start = start.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (start.Length == 2 && start[1] == ':') start += Path.DirectorySeparatorChar;

        GameInstall? direct = Inspect(start);
        if (direct is not null)
            return (direct, $"the folder you picked is the game folder");

        // Pointed inside the game (…\GF2 Game\GF2_Exilium_Data, …\GF2 Game\BepInEx\…).
        string? up = start;
        for (int i = 0; i < 3; i++)
        {
            up = Path.GetDirectoryName(up);
            if (string.IsNullOrEmpty(up)) break;
            GameInstall? parent = Inspect(up);
            if (parent is not null)
                return (parent, $"the game folder is above the folder you picked");
        }

        // Pointed above the game: the Darkwinter layout is …\GF2Exilium\GF2 Game, and users pick
        // "GF2Exilium" or "Exilium Standalone Global" — level order finds the shallowest game first.
        GameInstall? incomplete = null;
        var queue = new Queue<(string Directory, int Depth)>();
        queue.Enqueue((start, 0));
        int visited = 0;
        while (queue.Count > 0 && visited <= 3000)
        {
            (string directory, int depth) = queue.Dequeue();
            if (depth > 0)
            {
                GameInstall? hit = Inspect(directory);
                if (hit is not null)
                {
                    if (hit.Supported) return (hit, $"found the game folder inside the one you picked");
                    incomplete ??= hit;
                }
            }

            if (depth >= 3) continue;
            foreach (string child in SafeDirectories(directory))
            {
                if (IsNoise(child)) continue;
                queue.Enqueue((child, depth + 1));
                if (++visited > 3000) break;
            }
        }

        if (incomplete is not null)
            return (incomplete, $"the only game folder found is incomplete");

        return (null,
            "No GF2_Exilium.exe was found in that folder, three levels above it, or three levels below it.\n\n" +
            "Pick the folder that contains GF2_Exilium.exe — for Darkwinter that is GF2 Game inside GF2Exilium.");
    }


    /// <summary>%LOCALAPPDATA%\ElmoSimulator\setup-state.json — the folder the user chose last time.</summary>
    public static string StatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElmoSimulator", "setup-state.json");

    public static string? LoadLastFolder()
    {
        try
        {
            JsonNode? node = JsonNode.Parse(File.ReadAllText(StatePath));
            return node?["gameFolder"]?.GetValue<string>();
        }
        catch
        {
            return null;
        }
    }

    public static void SaveLastFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            JsonNode? existing = File.Exists(StatePath) ? JsonNode.Parse(File.ReadAllText(StatePath)) : null;
            var node = existing as JsonObject ?? new JsonObject();
            node["gameFolder"] = folder;
            File.WriteAllText(StatePath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // A read-only profile must not break an install.
        }
    }

    /// <summary>The port the portable PostgreSQL listens on, remembered across runs.</summary>
    public static int? LoadPort()
    {
        try
        {
            JsonNode? node = JsonNode.Parse(File.ReadAllText(StatePath));
            return node?["pgPort"]?.GetValue<int>();
        }
        catch
        {
            return null;
        }
    }

    public static void SavePort(int port)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            JsonNode? existing = File.Exists(StatePath) ? JsonNode.Parse(File.ReadAllText(StatePath)) : null;
            var node = existing as JsonObject ?? new JsonObject();
            node["pgPort"] = port;
            File.WriteAllText(StatePath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Not fatal: the default port is used next time.
        }
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try { return Directory.GetDirectories(path); }
        catch { return Array.Empty<string>(); }
    }

    private static IReadOnlyList<GameInstall> DedupeAndInspect(IEnumerable<(string Path, string Source)> candidates)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GameInstall>();
        foreach ((string path, string source) in candidates)
        {
            string full;
            try { full = Path.GetFullPath(path); }
            catch { continue; }

            if (!seen.Add(full)) continue;
            GameInstall? install = Inspect(full, source);
            if (install is not null) result.Add(install);
        }

        return result;
    }

    /// <summary>Steam roots: HKCU SteamPath (fallback HKLM InstallPath) plus every libraryfolders.vdf path.</summary>
    private static IEnumerable<string> SteamLibraryRoots()
    {
        string? steamPath = null;
        try
        {
            steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                        ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        }
        catch { }

        var roots = new List<string>();
        if (string.IsNullOrWhiteSpace(steamPath)) return roots;

        roots.Add(steamPath);
        string vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) return roots;

        foreach (string line in File.ReadLines(vdf))
        {
            int idx = line.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            string[] parts = line[idx..].Split('"', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string lib = parts[^1].Trim();
                if (lib.Length > 2) roots.Add(lib);
            }
        }

        return roots.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Uninstall entries whose display name mentions the game, from machine and user roots.</summary>
    private static IEnumerable<(string Name, string Location, string Icon)> UninstallEntries()
    {
        var result = new List<(string, string, string)>();
        foreach (RegistryKey hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (string sub in new[]
                     {
                         @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                         @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                     })
            {
                using RegistryKey? key = hive.OpenSubKey(sub);
                if (key is null) continue;

                foreach (string name in key.GetSubKeyNames())
                {
                    using RegistryKey? entry = key.OpenSubKey(name);
                    string? display = entry?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(display)) continue;
                    if (!Regex.IsMatch(display, "exilium|frontline|gf2", RegexOptions.IgnoreCase)) continue;

                    result.Add((
                        display,
                        entry?.GetValue("InstallLocation") as string ?? "",
                        entry?.GetValue("DisplayIcon") as string ?? ""));
                }
            }
        }

        return result;
    }

    /// <summary>Validate one folder and identify its build from GameAssembly.dll's SizeOfImage.</summary>
    public static GameInstall? Inspect(string folder, string source = "browse")
    {
        string exe = Path.Combine(folder, "GF2_Exilium.exe");
        string assembly = Path.Combine(folder, "GameAssembly.dll");
        if (!File.Exists(exe)) return null;

        if (!File.Exists(assembly))
            return new GameInstall(folder, source, null, "?", false, "GameAssembly.dll is missing — is this the game folder?");

        // A copy that lost its Unity data folder still has the exe and the assembly; it must be
        // refused here rather than at launch (a partial copy is the common failure with copied games).
        if (!Directory.Exists(Path.Combine(folder, "GF2_Exilium_Data")))
            return new GameInstall(folder, source, null, "?", false,
                "incomplete copy — GF2_Exilium_Data is missing");

        string? tableVersion = null;
        uint? size = SizeOfImage(assembly);

        // P548: the build is not the content. `SizeOfImage` identifies the binary; the table set can be older than
        // the release (a copied client that never ran the update), and that is what decides which banners exist.
        if (size is not null)
        {
            string held = ReadClientFacts(folder).StcVersion;
            if (held.Length > 0) tableVersion = held;
        }

        return size switch
        {
            0x05E1C000 => new GameInstall(folder, source, "global-3.0.5400-mica-us", "3.0.5400", true,
                "Darkwinter standalone 3.0.5400 — fully supported"),
            0x05525000 => new GameInstall(folder, source, "haoplay-3.0.5388", "3.0.5388", true,
                "Steam / HaoPlay 3.0.5388 — supported (profile derived 2026-11-29)"),
            0x05D72000 => new GameInstall(folder, source, "cn-4.0.5136", "4.0.5136", false,
                "CN client 4.0.5136 — out of scope for this release"),
            0x04E81000 => new GameInstall(folder, source, "global-2.0.3936.14631", "2.0.3936", false,
                "HaoPlay 2.0.3936 — the server's version pins target 3.0; not supported"),
            0x05740000 => new GameInstall(folder, source, "global-2.7.4330-mica-us", "2.7.4330", false,
                "Standalone 2.7.4330 — superseded; not supported"),
            null => new GameInstall(folder, source, null, "?", false, "GameAssembly.dll could not be read"),
            _ => new GameInstall(folder, source, null, "?", false,
                $"Unrecognised GameAssembly.dll (SizeOfImage 0x{size:X}) — the patcher would refuse it"),
        } is { } install
            ? install with { TableVersion = tableVersion }
            : null;
    }

    /// <summary>PE SizeOfImage — the patcher's own build discriminator.</summary>
    public static uint? SizeOfImage(string pePath)
    {
        try
        {
            using var fs = File.OpenRead(pePath);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt16() != 0x5A4D) return null;   // MZ
            fs.Seek(0x3C, SeekOrigin.Begin);
            int peOffset = br.ReadInt32();
            fs.Seek(peOffset, SeekOrigin.Begin);
            if (br.ReadUInt32() != 0x00004550) return null; // PE\0\0
            fs.Seek(peOffset + 24 + 56, SeekOrigin.Begin);
            return br.ReadUInt32();
        }
        catch
        {
            return null;
        }
    }

    // ---- prerequisites -------------------------------------------------------------------

    public sealed record PostgresProbe(bool Ok, string Message, string ServerVersion);

    /// <summary>One PostgreSQL installation the Windows installer registered.</summary>
    public sealed record PostgresInstall(
        string Branding, string BaseDirectory, string Version, string ServiceName,
        string SuperUser, string DataDirectory, int Port);

    /// <summary>
    /// Every local PostgreSQL that Windows knows about. The installer writes the whole record under
    /// HKLM\SOFTWARE\PostgreSQL\Installations\*, so this is a lookup — no service enumeration, no scan.
    /// </summary>
    public static IReadOnlyList<PostgresInstall> DetectPostgresInstalls()
    {
        var found = new List<PostgresInstall>();
        foreach (string root in new[] { @"SOFTWARE\PostgreSQL\Installations", @"SOFTWARE\WOW6432Node\PostgreSQL\Installations" })
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(root);
            if (key is null) continue;

            foreach (string name in key.GetSubKeyNames())
            {
                using RegistryKey? sub = key.OpenSubKey(name);
                if (sub is null) continue;

                string baseDirectory = sub.GetValue("Base Directory") as string ?? "";
                if (baseDirectory.Length == 0 || !File.Exists(Path.Combine(baseDirectory, "bin", "psql.exe"))) continue;

                string dataDirectory = sub.GetValue("Data Directory") as string ?? "";
                found.Add(new PostgresInstall(
                    sub.GetValue("Branding") as string ?? name,
                    baseDirectory,
                    sub.GetValue("Version") as string ?? "",
                    sub.GetValue("Service ID") as string ?? "",
                    sub.GetValue("Super User") as string ?? "postgres",
                    dataDirectory,
                    ReadConfiguredPort(Path.Combine(dataDirectory, "postgresql.conf"))));
            }
        }

        return found.OrderByDescending(i => i.Version, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int ReadConfiguredPort(string configPath)
    {
        try
        {
            foreach (string line in File.ReadLines(configPath))
            {
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("port", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = trimmed.Split('=', 2);
                if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out int configured) && configured > 0)
                    return configured;
            }
        }
        catch
        {
            // No readable config — fall back to the default.
        }

        return 5432;
    }

    /// <summary>Service state without a service-control dependency: `sc query` and two substrings.</summary>
    public static string ServiceState(string serviceName)
    {
        if (string.IsNullOrEmpty(serviceName)) return "unknown";
        try
        {
            var start = new ProcessStartInfo("sc.exe", $"query \"{serviceName}\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process? process = Process.Start(start);
            if (process is null) return "unknown";
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

            if (output.Contains("RUNNING", StringComparison.Ordinal)) return "running";
            if (output.Contains("STOPPED", StringComparison.Ordinal)) return "stopped";
            return "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>
    /// Connect without asking for anything. PostgreSQL on Windows was set up with a password the user
    /// chose months ago; try the values it is most often set to, and only fall back to the password field
    /// when none of them is accepted.
    /// </summary>
    public static (PostgresProbe Probe, string Password) AutoConnect(PostgresInstall install)
    {
        foreach (string candidate in new[] { "", "postgres", "password", "admin" })
        {
            PostgresProbe probe = ProbePostgres("localhost", install.Port, install.SuperUser, candidate);
            if (probe.Ok) return (probe, candidate);
        }

        return (new PostgresProbe(false, "no default credential was accepted", ""), "");
    }

    /// <summary>
    /// Locate psql.exe — every PostgreSQL install ships it, so the setup needs no database driver
    /// and no NuGet dependency. Highest versioned install under Program Files wins; PATH is the
    /// fallback.
    /// </summary>
    public static string? FindPsql()
    {
        // The portable install the setup made itself wins: it is the one whose cluster we manage.
        if (File.Exists(PostgresPortable.PsqlPath)) return PostgresPortable.PsqlPath;

        foreach (string root in new[] { @"C:\Program Files\PostgreSQL", @"C:\Program Files (x86)\PostgreSQL" })
        {
            if (!Directory.Exists(root)) continue;

            foreach (string dir in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string candidate = Path.Combine(dir, "bin", "psql.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    private static (int ExitCode, string Output) RunPsql(
        string psql, string host, int port, string user, string password, string database, string sql)
    {
        // ArgumentList, not a hand-built argument string: SQL for this schema is full of double-quoted
        // identifiers ("Accounts", "Uid"), and the Windows command-line quoting ate them.
        var info = new ProcessStartInfo
        {
            FileName = psql,
            // P544: same rule as PostgresPortable.Run — never inherit the caller's working directory.
            WorkingDirectory = Path.GetDirectoryName(psql) ?? Environment.CurrentDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in new[]
                 {
                     "-w", "-h", host, "-p", port.ToString(), "-U", user, "-d", database,
                     "-t", "-A", "-v", "ON_ERROR_STOP=1", "-c", sql,
                 })
            info.ArgumentList.Add(argument);

        return RunPsqlProcess(info, password, 15_000);
    }

    /// <summary>Run a .sql file — the starter snapshot is one self-contained transaction.</summary>
    private static (int ExitCode, string Output) RunPsqlFile(
        string psql, string host, int port, string user, string password, string database, string filePath)
    {
        var info = new ProcessStartInfo
        {
            FileName = psql,
            // P544: same rule as PostgresPortable.Run — never inherit the caller's working directory.
            WorkingDirectory = Path.GetDirectoryName(psql) ?? Environment.CurrentDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in new[]
                 {
                     "-w", "-h", host, "-p", port.ToString(), "-U", user, "-d", database,
                     "-v", "ON_ERROR_STOP=1", "-f", filePath,
                 })
            info.ArgumentList.Add(argument);

        return RunPsqlProcess(info, password, 600_000);
    }

    /// <summary>Runs a PostgreSQL client and reads its output without waiting on inherited pipes.</summary>
    private static (int ExitCode, string Output) RunPsqlProcess(ProcessStartInfo info, string password, int timeoutMs)
    {
        info.Environment["PGPASSWORD"] = password;
        info.Environment["PGCLIENTENCODING"] = "UTF8";
        info.Environment["PGCONNECT_TIMEOUT"] = "10";

        using Process process = Process.Start(info)!;
        if (info.RedirectStandardInput) process.StandardInput.Close();

        var collected = new System.Text.StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (collected) collected.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* gone */ }
            return (-1, "psql did not answer in time");
        }

        try
        {
            process.CancelOutputRead();
            process.CancelErrorRead();
        }
        catch
        {
            // Pipe already closed.
        }

        lock (collected) return (process.ExitCode, collected.ToString().Trim());
    }

    /// <summary>Generic child process with a password environment and a hard timeout (pg_dump).</summary>
    private static (int ExitCode, string Output) RunProcess(string exe, string[] arguments, string password, int timeoutMs)
    {
        var info = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return RunPsqlProcess(info, password, timeoutMs);
    }

    public static PostgresProbe ProbePostgres(string host, int port, string user, string password)
    {
        string? psql = FindPsql();
        if (psql is null)
            return new PostgresProbe(false,
                "psql.exe not found. Install PostgreSQL 16 (postgresql.org/download) and re-run the setup.", "");

        var (code, output) = RunPsql(psql, host, port, user, password, "postgres", "SELECT version()");
        return code == 0
            ? new PostgresProbe(true, "PostgreSQL reachable", output)
            : new PostgresProbe(false, output, "");
    }

    public static (bool Ok, string Message) CreateDatabase(string host, int port, string user, string password, string database)
    {
        string? psql = FindPsql();
        if (psql is null) return (false, "psql.exe not found — install PostgreSQL first");

        var (existsCode, existsOut) = RunPsql(psql, host, port, user, password, "postgres",
            $"SELECT 1 FROM pg_database WHERE datname = '{database.Replace("'", "''")}'");
        if (existsCode != 0) return (false, existsOut);
        if (existsOut.Trim() == "1") return (true, $"database '{database}' already exists");

        var (createCode, createOut) = RunPsql(psql, host, port, user, password, "postgres",
            $"CREATE DATABASE \"{database.Replace("\"", "\"\"")}\"");
        return createCode == 0
            ? (true, $"database '{database}' created")
            : (false, createOut);
    }

    public static bool PortIsFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---- certificate ---------------------------------------------------------------------

    public const string CertificateSubject = "ElmoSimulator Localhost";

    /// <summary>
    /// Create (or reuse) a self-signed certificate with SAN IP:127.0.0.1, store it in
    /// CurrentUser\My with its private key, and trust it in CurrentUser\\Root. Returns the thumbprint.
    /// </summary>
    public static string EnsureCertificate(out bool reused, out string trustMessage)
    {
        using (var my = new X509Store(StoreName.My, StoreLocation.CurrentUser))
        {
            my.Open(OpenFlags.ReadWrite);
            foreach (X509Certificate2 existing in my.Certificates.Find(
                         X509FindType.FindBySubjectDistinguishedName, $"CN={CertificateSubject}", false))
            {
                if (HasLoopbackSan(existing) && existing.HasPrivateKey &&
                    existing.NotAfter > DateTime.Now.AddDays(30))
                {
                    reused = true;
                    TrustRoot(existing, out trustMessage);
                    return existing.Thumbprint;
                }
            }
        }

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={CertificateSubject}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));

        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());

        using X509Certificate2 ephemeral = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));

        // Persist with the private key in the user's store (CreateSelfSigned alone keeps it in memory).
        byte[] pfx = ephemeral.Export(X509ContentType.Pfx);
        var persisted = new X509Certificate2(
            pfx, (string?)null, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);

        using (var my = new X509Store(StoreName.My, StoreLocation.CurrentUser))
        {
            my.Open(OpenFlags.ReadWrite);
            my.Add(persisted);
        }

        TrustRoot(persisted, out trustMessage);
        reused = false;
        return persisted.Thumbprint;
    }

    /// <summary>
    /// Trust the certificate for this Windows account. Uses certutil rather than X509Store.Add: adding a CA
    /// to CurrentUser\\Root from a GUI process makes Windows raise its own Security Warning, and that dialog
    /// opened *behind* the installer -- the wizard sat on "installing..." while the prompt waited for a Yes
    /// nobody could see. certutil performs the same store write from a console process, so no dialog exists.
    /// </summary>
    private static bool TrustRoot(X509Certificate2 certificate, out string message)
    {
        using (var root = new X509Store(StoreName.Root, StoreLocation.CurrentUser))
        {
            root.Open(OpenFlags.ReadOnly);
            if (root.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false).Count > 0)
            {
                message = "already trusted in CurrentUser\\Root";
                return true;
            }
        }

        string cerFile = Path.Combine(Path.GetTempPath(), $"elmo-trust-{Guid.NewGuid():N}.cer");
        try
        {
            File.WriteAllBytes(cerFile, certificate.Export(X509ContentType.Cert));

            var info = new ProcessStartInfo("certutil", $"-user -addstore -f Root \"{cerFile}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using Process? process = Process.Start(info);
            if (process is null)
            {
                message = "certutil could not be started";
                return false;
            }

            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(60_000);
            if (!process.HasExited || process.ExitCode != 0)
            {
                message = $"certutil failed (exit {(process.HasExited ? process.ExitCode : -1)}): {output.Trim()}";
                return false;
            }

            message = "trusted in CurrentUser\\Root (certutil)";
            return true;
        }
        catch (Exception ex)
        {
            message = $"could not trust the certificate: {ex.Message}";
            return false;
        }
        finally
        {
            try { File.Delete(cerFile); } catch { /* temp file */ }
        }
    }

    private static bool HasLoopbackSan(X509Certificate2 certificate)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension san)
            {
                foreach (IPAddress address in san.EnumerateIPAddresses())
                {
                    if (address.Equals(IPAddress.Loopback)) return true;
                }
            }
        }
        return false;
    }

    // ---- deployment ----------------------------------------------------------------------

    public sealed record StepResult(bool Ok, string Message);

    /// <summary>
    /// True when this wizard's own copy is deployed — the exe is then a control panel, not a wizard.
    /// An empty connection string means the install never ran: a fresh publish must not look installed.
    /// </summary>
    public bool IsInstalled =>
        File.Exists(Path.Combine(InstallRoot, ServerExe)) &&
        File.Exists(Path.Combine(InstallRoot, "appsettings.json")) &&
        !string.IsNullOrWhiteSpace(ConnectionString);

    /// <summary>The connection string the install wrote (ConnectionStrings:Postgres), or null.</summary>
    public string? ConnectionString
    {
        get
        {
            try
            {
                string path = Path.Combine(InstallRoot, "appsettings.json");
                if (!File.Exists(path)) return null;
                JsonNode? node = JsonNode.Parse(File.ReadAllText(path));
                return node?["ConnectionStrings"]?["Postgres"]?.GetValue<string>();
            }
            catch
            {
                return null;
            }
        }
    }

    private static Dictionary<string, string> ParseConnection(string connection) =>
        connection.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0].Trim().ToLowerInvariant(), pair => pair[1].Trim());

    /// <summary>
    /// Restore the starter account from payload\sql\starter-account.sql. The file is self-contained
    /// (BEGIN … COMMIT, deletes and re-inserts every account-scoped table, stage history included), so
    /// one psql invocation is the whole operation. A pg_dump runs first as a safety net.
    /// </summary>
    public StepResult ResetStarter(Action<string> log, string? databaseOverride = null)
    {
        string? connection = ConnectionString;
        if (connection is null)
            return new StepResult(false, "appsettings.json has no connection string — run the setup again");

        Dictionary<string, string> parts = ParseConnection(connection);
        string host = parts.GetValueOrDefault("host", "localhost");
        string portText = parts.GetValueOrDefault("port", "5432");
        string user = parts.GetValueOrDefault("username", "postgres");
        string password = parts.GetValueOrDefault("password", "");
        string database = databaseOverride ?? parts.GetValueOrDefault("database", "elmosimulator");
        if (!int.TryParse(portText, out int port)) port = 5432;

        string sqlPath = Path.Combine(PayloadRoot, "sql", "starter-account.sql");
        if (!File.Exists(sqlPath)) return new StepResult(false, $"starter-account.sql is missing ({sqlPath})");

        string? psql = FindPsql();
        if (psql is null) return new StepResult(false, "psql.exe not found — PostgreSQL is not installed");

        // Safety net: a compressed dump of the whole database before anything is deleted.
        string backups = Path.Combine(InstallRoot, "backups");
        Directory.CreateDirectory(backups);
        string dumpPath = Path.Combine(backups, $"starter-{DateTime.Now:yyyyMMdd-HHmmss}.dump");
        string pgDump = Path.Combine(Path.GetDirectoryName(psql)!, "pg_dump.exe");
        if (File.Exists(pgDump))
        {
            (int dumpCode, string dumpOut) = RunProcess(pgDump,
                new[] { "-w", "-h", host, "-p", port.ToString(), "-U", user, "-d", database, "-Fc", "-f", dumpPath },
                password, 300_000);
            log(dumpCode == 0
                ? $"backup: {dumpPath}"
                : $"backup skipped ({dumpOut.Split('\n')[0]}) — continuing");
        }

        // The snapshot deletes and re-inserts account-scoped rows only; it expects the Accounts row to
        // exist. On a fresh database nobody has logged in yet, so ensure uid 1 first — a no-op when it does.
        (int ensureCode, string ensureOut) = RunPsql(psql, host, port, user, password, database,
            "INSERT INTO \"Accounts\" (\"Uid\",\"Email\",\"PasswordHash\",\"IsGuest\",\"TimeCreated\",\"TimeLastLogin\",\"BackgroundId\") " +
            "VALUES (1,'starter@localhost','',true,now(),now(),1001) ON CONFLICT (\"Uid\") DO NOTHING");
        if (ensureCode != 0) return new StepResult(false, $"could not ensure the account row: {ensureOut}");

        (int code, string output) = RunPsqlFile(psql, host, port, user, password, database, sqlPath);
        if (code != 0) return new StepResult(false, $"reset failed: {output}");
        (int countCode, string counts) = RunPsql(psql, host, port, user, password, database,
            "SELECT (SELECT count(*) FROM \"Guns\"), (SELECT count(*) FROM \"Items\"), (SELECT count(*) FROM \"StageRecords\")");
        log($"starter account restored{(countCode == 0 ? $" — guns/items/stages: {counts}" : "")}");
        return new StepResult(true, "starter account restored");
    }

    /// <summary>
    /// The server refuses to start without Resources\Tables, and it would otherwise fetch 204 MB from the
    /// CDN. The release carries that data zipped in payload\Tables; this unpacks it once.
    /// </summary>
    public StepResult EnsureTables(Action<string> log, string? clientFolder = null)
    {
        string tablesDir = Path.Combine(InstallRoot, "Resources", "Tables");
        string versionFile = Path.Combine(tablesDir, "version.txt");
        if (File.Exists(versionFile)) return new StepResult(true, "tables present");

        string payloadDir = Path.Combine(PayloadRoot, "Tables");
        string? zip = Directory.Exists(payloadDir)
            ? Directory.GetFiles(payloadDir, "tables-*.zip").FirstOrDefault()
            : null;
        if (zip is null) return new StepResult(false, "payload/Tables is missing - the table data was not bundled");

        string version = Path.GetFileNameWithoutExtension(zip)["tables-".Length..];
        string root = Path.GetFullPath(tablesDir + Path.DirectorySeparatorChar);
        Directory.CreateDirectory(tablesDir);

        using (ZipArchive archive = ZipFile.OpenRead(zip))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"zip entry escapes the tables folder: {entry.FullName}");

                if (entry.Name.Length == 0)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }

        File.WriteAllText(versionFile, version);
        log($"tables: {Directory.GetFiles(tablesDir, "*.bytes", SearchOption.AllDirectories).Length} files, version {version}");

        // P548: the table set the release bundles and the set the client actually holds can differ — a copied
        // client that never ran the update is the common case, and the server would then delete these 705 MB at
        // first start and re-download the client's older set, silently losing the new content. Say it at install.
        string? folder = clientFolder ?? LoadLastFolder();
        InstallerService.ClientFacts? client = folder is null ? null : ReadClientFacts(folder);
        if (client is { StcVersion.Length: > 0 } && client.StcVersion != version)
        {
            log($"tables: WARNING — this client is on table set {client.StcVersion}, the release bundles {version}. " +
                $"The server will download {client.StcVersion} at first start, so the new content will not appear " +
                $"until that client copy is updated.");
        }

        return new StepResult(true, $"tables installed (version {version})");
    }

    /// <summary>
    /// The version this build was published as — `-p:Version=…` from `scripts/build-release.ps1`, surfaced through the
    /// assembly's informational version.
    /// </summary>
    /// <remarks>
    /// P536 §3: `DisplayVersion` was a hardcoded `"0.1.0"` literal at both call sites, so Apps &amp; Features showed
    /// `0.1.0` for every release since the first one, whatever the folder or the zip said.
    /// </remarks>
    public static string ReleaseVersion
    {
        get
        {
            Assembly? entry = Assembly.GetEntryAssembly();

            string? informational = entry?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                int plus = informational.IndexOf('+');   // SourceLink appends "+<commit>"
                return plus > 0 ? informational[..plus] : informational;
            }

            Version? version = entry?.GetName().Version;
            return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    /// <summary>
    /// The per-user Apps &amp; features entry. Windows users look there to uninstall, and without this key a
    /// working install looks missing. Per-user, so no elevation; removed by --uninstall.
    /// </summary>
    public StepResult RegisterUninstall(string version, Action<string> log)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ElmoSimulator")!;
            string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ElmoSimulator.exe");
            key.SetValue("DisplayName", "ElmoSimulator");
            key.SetValue("Publisher", "ElmoSimulator");
            key.SetValue("DisplayVersion", version);
            key.SetValue("InstallLocation", Path.GetDirectoryName(exe)!);
            key.SetValue("DisplayIcon", exe + ",0");
            key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            key.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --yes");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)FolderSizeKB(Path.GetDirectoryName(exe)!), RegistryValueKind.DWord);
            log("registered in Apps & features");
            return new StepResult(true, "uninstall entry written");
        }
        catch (Exception ex)
        {
            log($"could not register in Apps & features: {ex.Message}");
            return new StepResult(false, ex.Message);
        }
    }

    private static long FolderSizeKB(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length) / 1024;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Remove the private PostgreSQL: stop the cluster, delete its folder, forget the connection.</summary>
    public StepResult RemovePortablePostgres(Action<string> log)
    {
        if (!PostgresPortable.IsInstalled && !Directory.Exists(PostgresPortable.Root))
            return new StepResult(false, "there is no private PostgreSQL to remove");

        (_, string message) = PostgresPortable.Stop();
        log($"private PostgreSQL: {message}");

        try
        {
            Directory.Delete(PostgresPortable.Root, recursive: true);
            log($"deleted {PostgresPortable.Root}");
        }
        catch (Exception ex)
        {
            return new StepResult(false, $"could not delete {PostgresPortable.Root}: {ex.Message}");
        }

        try
        {
            string settings = Path.Combine(InstallRoot, "appsettings.json");
            if (File.Exists(settings))
            {
                JsonNode root = JsonNode.Parse(File.ReadAllText(settings)) ?? new JsonObject();
                root["ConnectionStrings"] ??= new JsonObject();
                root["ConnectionStrings"]!["Postgres"] = "";
                File.WriteAllText(settings, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                log("connection string cleared - run setup again to reinstall");
            }
        }
        catch (Exception ex)
        {
            log($"could not clear the connection string: {ex.Message}");
        }

        return new StepResult(true, "private PostgreSQL removed");
    }

    /// <summary>Full uninstall: processes, private cluster, certificates, shortcut, registry, then the folder.</summary>
    public StepResult Uninstall(Action<string> log)
    {
        StopServer(log);
        if (PostgresPortable.IsInstalled) RemovePortablePostgres(log);

        int certs = 0;
        foreach (string storeName in new[] { "My", "Root" })
        {
            using var store = new X509Store(storeName, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            foreach (X509Certificate2 cert in store.Certificates
                         .Where(c => c.Subject.Contains("ElmoSimulator", StringComparison.OrdinalIgnoreCase)))
            {
                store.Remove(cert);
                certs++;
            }
        }

        log($"certificates removed: {certs}");

        string shortcut = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ElmoSimulator.lnk");
        try
        {
            if (File.Exists(shortcut))
            {
                File.Delete(shortcut);
                log("desktop shortcut removed");
            }
        }
        catch
        {
            // Not fatal.
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ElmoSimulator", throwOnMissingSubKey: false);
            log("Apps & features entry removed");
        }
        catch
        {
            // Not fatal.
        }

        string releaseRoot = Path.GetFullPath(Path.Combine(InstallRoot, ".."));
        string command = "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + releaseRoot + "\"";
        try
        {
            // P544: cmd must not start inside the folder it is about to delete — its working directory is a
            // handle on that folder and rmdir fails with "being used by another process".
            Process.Start(new ProcessStartInfo("cmd.exe", command)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath(),
            });
            log($"deleting {releaseRoot} in two seconds");
        }
        catch (Exception ex)
        {
            log($"could not schedule the folder delete: {ex.Message}");
        }

        return new StepResult(true, "uninstalled");
    }

    /// <summary>Desktop shortcut to the panel, so day two starts from an icon rather than a folder.</summary>
    public static bool CreateDesktopShortcut(string target, string name, Action<string> log)
    {
        try
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                log("shortcut skipped: WScript.Shell is unavailable");
                return false;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
            dynamic shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = Path.GetDirectoryName(target);
            shortcut.IconLocation = target + ",0";
            shortcut.Save();
            log($"desktop shortcut: {path}");
            return true;
        }
        catch (Exception ex)
        {
            log($"shortcut skipped: {ex.Message}");
            return false;
        }
    }

    /// <summary>Stop the emulator server, whether this session started it or a previous one did.</summary>
    public StepResult StopServer(Action<string> log)
    {
        if (Server is { HasExited: false })
        {
            try { Server.Kill(entireProcessTree: true); } catch { /* already gone */ }
            Server = null;
            log("server stopped");
            return new StepResult(true, "server stopped");
        }

        // P544: match the server image EXACTLY. The old filter was "image path starts with InstallRoot",
        // which also describes this installer — `ElmoSimulator.exe` sits at the release root — so a panel
        // that had not started the server itself could kill itself here.
        string serverImage = Path.GetFullPath(Path.Combine(InstallRoot, "Server", ServerExe));
        int stopped = 0;
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ServerExe)))
        {
            try
            {
                string? path = process.MainModule?.FileName;
                if (path is null) continue;
                if (!string.Equals(Path.GetFullPath(path), serverImage, StringComparison.OrdinalIgnoreCase)) continue;
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
                stopped++;
            }
            catch
            {
                // Access denied or already exited — not ours to force.
            }
        }

        if (stopped == 0)
        {
            // P549: the image scan cannot see a server started from an elevated console (MainModule throws for a
            // process owned by another integrity level), yet it holds the port — and the panel then claimed "no
            // server process was running" while the headline read "listening on 7001".
            int pid = ListenerPid(GamePort);
            if (pid > 0)
            {
                try
                {
                    using Process owner = Process.GetProcessById(pid);
                    if (string.Equals(owner.ProcessName, Path.GetFileNameWithoutExtension(ServerExe), StringComparison.OrdinalIgnoreCase))
                    {
                        owner.Kill(entireProcessTree: true);
                        owner.WaitForExit(5000);
                        log($"server stopped (pid {pid}, started outside this panel)");
                        return new StepResult(true, "server stopped (it was started outside the panel)");
                    }
                }
                catch
                {
                    return new StepResult(false,
                        $"the server on port {GamePort} runs with higher rights (pid {pid}) — close its console window");
                }
            }

            return new StepResult(false, "no server process was running");
        }

        log($"server stopped ({stopped} process)");
        return new StepResult(true, "server stopped");
    }

    /// <summary>
    /// The first payload file that is missing, or null when the release is complete. Defender can
    /// quarantine launcher.exe out of the extracted folder before the installer ever runs; naming the
    /// file turns that into an instruction instead of "payload file missing".
    /// </summary>
    public string? MissingPayloadFile()
    {
        foreach (string name in new[] { PatcherDll, LauncherExe })
        {
            if (!File.Exists(Path.Combine(PayloadRoot, "Patcher", name))) return $"payload/Patcher/{name}";
        }

        string tables = Path.Combine(PayloadRoot, "Tables");
        if (!Directory.Exists(tables) || Directory.GetFiles(tables, "tables-*.zip").Length == 0)
            return "payload/Tables/tables-*.zip";

        string postgres = Path.Combine(PayloadRoot, "PostgreSQL");
        if (!Directory.Exists(postgres) || Directory.GetFiles(postgres, "*.zip").Length == 0)
            return "payload/PostgreSQL/*.zip";

        if (!File.Exists(Path.Combine(PayloadRoot, "sql", "starter-account.sql")))
            return "payload/sql/starter-account.sql";

        return null;
    }

    // ---- Windows Defender ------------------------------------------------------------------

    /// <summary>
    /// Real-time protection plus our launcher is a false-positive generator: it is unsigned and its job is
    /// CreateProcessA (suspended) → WriteProcessMemory → CreateRemoteThread, which is the shape
    /// Trojan:Win32/Bearfoos.A!ml flags. Ask Defender whether this machine would eat the file.
    /// </summary>
    public static (bool NeedsExclusion, string Detail) DefenderExclusionState(string path)
    {
        try
        {
            string quoted = path.Replace("'", "''");
            var info = new ProcessStartInfo("powershell",
                "-NoProfile -Command \"if (-not (Get-MpComputerStatus).RealTimeProtectionEnabled) { 'no-realtime' } " +
                $"elseif ((Get-MpPreference).ExclusionPath -contains '{quoted}') {{ 'excluded' }} else {{ 'needs-exclusion' }}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using Process? process = Process.Start(info);
            if (process is null) return (false, "Defender state unknown (could not run PowerShell)");

            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(30_000);

            return output switch
            {
                "no-realtime" => (false, "real-time protection is off"),
                "excluded" => (false, "the game folder is already excluded"),
                "needs-exclusion" => (true, "real-time protection is on and the game folder is not excluded"),
                _ => (false, $"Defender state unknown ({output})"),
            };
        }
        catch (Exception ex)
        {
            return (false, $"Defender state unknown ({ex.Message})");
        }
    }

    /// <summary>Adds Defender exclusions; the call needs an administrator, so Windows shows a UAC prompt.</summary>
    public static bool AddDefenderExclusion(IEnumerable<string> paths, out string message)
    {
        string list = string.Join(",", paths.Select(p => "'" + p.Replace("'", "''") + "'"));
        try
        {
            var info = new ProcessStartInfo("powershell",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"Add-MpPreference -ExclusionPath {list}\"")
            {
                UseShellExecute = true,       // required for the runas verb
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using Process? process = Process.Start(info);
            if (process is null)
            {
                message = "the elevated process could not be started";
                return false;
            }

            process.WaitForExit(180_000);
            message = process.ExitCode == 0 ? "exclusion added" : $"elevated command exited {process.ExitCode}";
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            message = "administrator approval was declined";
            return false;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    /// <summary>Copy goon.dll + launcher.exe next to the game executable, backing up what was there.</summary>
    public StepResult DeployPatcher(GameInstall game, Action<string> log)
    {
        string source = Path.Combine(PayloadRoot, "Patcher");
        if (!Directory.Exists(source))
            return new StepResult(false, $"patcher payload missing: {source}");

        foreach (string name in new[] { PatcherDll, LauncherExe })
        {
            string from = Path.Combine(source, name);
            if (!File.Exists(from)) return new StepResult(false, $"payload file missing: {from}");

            string to = Path.Combine(game.Path, name);
            if (File.Exists(to))
            {
                string backup = $"{to}.bak-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Copy(to, backup, overwrite: false);
                log($"backed up {name} -> {Path.GetFileName(backup)}");
            }

            File.Copy(from, to, overwrite: true);
            log($"deployed {name} ({new FileInfo(to).Length:N0} B)");
        }

        return new StepResult(true, "patcher payload deployed");
    }

    /// <summary>Write the connection string and certificate thumbprint into the server configuration.</summary>
    public StepResult WriteConfiguration(string connectionString, string thumbprint, Action<string> log)
    {
        string path = Path.Combine(InstallRoot, "appsettings.json");
        if (!File.Exists(path))
            return new StepResult(false, $"server configuration not found: {path}");

        JsonNode root = JsonNode.Parse(File.ReadAllText(path)) ?? new JsonObject();
        root["ConnectionStrings"] ??= new JsonObject();
        root["ConnectionStrings"]!["Postgres"] = connectionString;
        root["Tls"] ??= new JsonObject();
        root["Tls"]!["Thumbprint"] = thumbprint;
        root["Kestrel"] ??= new JsonObject();
        root["Kestrel"]!["Certificates"] ??= new JsonObject();
        root["Kestrel"]!["Certificates"]!["Default"] ??= new JsonObject();
        JsonNode cert = root["Kestrel"]!["Certificates"]!["Default"]!;
        cert["Thumbprint"] = thumbprint;
        cert["Store"] = "My";
        cert["Location"] = "CurrentUser";

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        log("appsettings.json updated (connection string + certificate thumbprint)");
        return new StepResult(true, "configuration written");
    }

    /// <summary>
    /// Per-build server pins. Darkwinter 3.0.5400 values are the ones the project ships; the HaoPlay
    /// 3.0.5388 pins are derived from its own build string and are marked unverified in the log.
    /// </summary>
    /// <summary>Unix time the client is served (2027-02-01 12:00 UTC — past Cecilia's gate, table set 1229935).</summary>
    /// <summary>
    /// The clock the client is served (SC_Sync.timestamp), 2027-02-01 12:00 UTC.
    /// </summary>
    /// <remarks>
    /// P553: this was 1797336000 (2026-12-15), which sits **44 days before Cecilia `1082`'s own visibility
    /// gate** — P243 measured her appearing at +90 d from 2026-10-30, i.e. 2027-01-28 12:00 UTC. The refitting
    /// room hides her by date, so "the clock is not ahead" and "Cecilia is missing from the dolls list" were
    /// the same fact. The pin now sits four days past that gate; Eagletta and the doll after her never appear
    /// at any date, so there is nothing further to gain by moving it again.
    /// </remarks>
    public const long ServerClockPin = 1801483200;

    /// <summary>
    /// The second rate-up doll per banner — `ELMO_SECOND_UP` as `scripts/run-server-global-3.0.cmd` sets it.
    /// </summary>
    /// <remarks>
    /// P539: the server takes only `f30` as featured unless this variable names a second doll. The 1229935 set
    /// releases Asteria on her own banner (255001), so the only custom rate-up left is **Cecilia 1082** beside
    /// Welrod 1063 on `257001` (P543). The generated `run-server.cmd` never wrote this line at all — the same class
    /// of omission as the clock pin.
    /// </remarks>
    public const string SecondUp = "257001:1082";

    /// <summary>The game server's TCP port.</summary>
    public const int GamePort = 7001;

    /// <summary>
    /// The PID listening on a TCP port, or 0 when nothing is. A server started from its own console has no
    /// handle here, and if that console was elevated its `MainModule` is unreadable to a non-elevated panel —
    /// the port is the only thing that still names it.
    /// </summary>
    public static int ListenerPid(int port)
    {
        try
        {
            var info = new ProcessStartInfo("netstat", "-ano")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process? netstat = Process.Start(info);
            if (netstat is null) return 0;
            string output = netstat.StandardOutput.ReadToEnd();
            netstat.WaitForExit(5000);
            foreach (string line in output.Split('\n'))
            {
                string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;
                if (!parts[1].EndsWith($":{port}", StringComparison.Ordinal)) continue;
                if (!parts[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(parts[4], out int pid)) return pid;
            }
        }
        catch
        {
            // netstat missing or refused — no answer is not an error here.
        }

        return 0;
    }

    /// <summary>
    /// The version pins a client can answer for itself — read from the files the launcher and the client
    /// already wrote, so the server is pinned to what this machine actually holds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// P545: these used to be two hardcoded branches (Darkwinter 3.0.5400 / HaoPlay 3.0.5388), and both carried
    /// guesses: the HaoPlay branch advertised the **Darkwinter** resource bucket `29578` while the HaoPlay
    /// launcher's own `config.ini` names `3.0.5388.15383.29764` (bucket `29764`), and neither branch could follow a
    /// client update without a rebuild.
    /// </para>
    /// <para>
    /// The sources, all on disk before the installer runs: `…\LocalCache\Data\Table\version.txt` (the table set),
    /// the `ClientRes_Windows\&lt;version&gt;` folder (the code-res version), and the launcher's `config.ini`
    /// one level above the game folder — `f_c_v` installed client, `f_ab_v` installed resource version, `f_r_*`
    /// what retail currently offers. `f_c_v` is empty until a client has downloaded, so `f_r_c_v` is the fallback,
    /// then the folder name, then the build profile's own version.
    /// </para>
    /// </remarks>
    public sealed record ClientFacts(
        string GameClientVersion,
        string CodeResVersion,
        string StcVersion,
        string ResVersion,
        string ClientSource,
        string CodeResSource,
        string StcSource,
        string ResSource,
        string Region = "");

    /// <summary>Reads the four version pins a client folder can answer for itself, with the source of each.</summary>
    public static ClientFacts ReadClientFacts(string gameFolder, string fallbackVersion = "3.0.5400")
    {
        string data = Path.Combine(gameFolder, "GF2_Exilium_Data", "LocalCache", "Data");
        string stc = ReadTrimmed(Path.Combine(data, "Table", "version.txt"));

        string codeRes = "";
        string codeResDir = Path.Combine(data, "ClientRes_Windows");
        if (Directory.Exists(codeResDir))
        {
            codeRes = Directory.GetDirectories(codeResDir)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault() ?? "";
        }

        Dictionary<string, string> ini = ReadIni(
            Path.Combine(Directory.GetParent(gameFolder)?.FullName ?? gameFolder, "config.ini"));

        string client = ini.GetValueOrDefault("f_c_v", "");
        string clientSource = "config.ini f_c_v";
        if (client.Length == 0)
        {
            client = ini.GetValueOrDefault("f_r_c_v", "");
            clientSource = "config.ini f_r_c_v";
        }

        if (client.Length == 0 && codeRes.Length > 0)
        {
            client = codeRes;
            clientSource = "ClientRes_Windows folder";
        }

        if (client.Length == 0)
        {
            client = fallbackVersion;
            clientSource = "build profile";
        }

        string res = ini.GetValueOrDefault("f_ab_v", "");
        string resSource = "config.ini f_ab_v";
        if (res.Length == 0)
        {
            res = ini.GetValueOrDefault("f_r_ab_v", "");
            resSource = "config.ini f_r_ab_v";
        }

        if (res.Length == 0) resSource = "none";

        if (codeRes.Length == 0) codeRes = client;

        // P556: the launcher names its region (HaoPlay's config.ini says `server_region=intl`, Darkwinter's
        // says `us`/nothing). The client renders the gacha table of THAT region folder, so the server has to
        // read the same one — it used to prefer `us` for every publisher.
        // P558: the launcher's `server_region` is a download region, not the game's server — the Haoplay
        // launcher says `asia` while GameConfig.cfg selects `intl`, and there is no `Tablesia` folder at all
        // (only intl, jp, kr, tw, us, vn). The game's own choice is SelectedServerName; read that first and keep
        // the ini value only as a fallback.
        string region = ReadSelectedServer(Path.Combine(data, "GameConfig.cfg"));
        if (region.Length == 0) region = ini.GetValueOrDefault("server_region", "");

        return new ClientFacts(
            client,
            codeRes,
            stc,
            res,
            clientSource,
            codeResDir.Length > 0 && Directory.Exists(codeResDir) ? "ClientRes_Windows folder" : "client version",
            stc.Length > 0 ? @"Table\version.txt" : "none",
            resSource,
            region);
    }

    /// <summary>Reads <c>SelectedServerName:</c> from <c>LocalCache\Data\GameConfig.cfg</c>, or "".</summary>
    private static string ReadSelectedServer(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            foreach (string line in File.ReadLines(path))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                if (!line[..colon].Trim().Equals("SelectedServerName", StringComparison.OrdinalIgnoreCase)) continue;
                return line[(colon + 1)..].Trim();
            }
        }
        catch
        {
            // An unreadable config is "no answer", which every caller falls back from.
        }

        return "";
    }

    private static string ReadTrimmed(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Minimal INI reader for the launcher's <c>config.ini</c>: <c>key=value</c>, sections ignored, keys case-insensitive.</summary>
    private static Dictionary<string, string> ReadIni(string path)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return values;

            foreach (string line in File.ReadAllLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#') || trimmed.StartsWith('['))
                    continue;

                int split = trimmed.IndexOf('=');
                if (split <= 0) continue;

                values[trimmed[..split].Trim()] = trimmed[(split + 1)..].Trim();
            }
        }
        catch
        {
            // An unreadable ini means no facts, which every caller falls back from.
        }

        return values;
    }

    public StepResult WriteRunScript(GameInstall game, int gamePort, Action<string> log)
    {
        string cmdPath = Path.Combine(InstallRoot, "run-server.cmd");
        bool haoplay = game.BuildId?.StartsWith("haoplay", StringComparison.OrdinalIgnoreCase) == true;

        // P545: the pins come from the client, not from a per-publisher branch. See ClientFacts for the sources;
        // the only values left hardcoded are the two fallbacks and the must-update thresholds below.
        ClientFacts facts = ReadClientFacts(game.Path, game.Version);

        string resVersion = facts.ResVersion;
        string resSource = facts.ResSource;
        if (resVersion.Length == 0)
        {
            resVersion = haoplay ? "3.0.5388.15383.29764" : "3.0.5400.15383.29578";
            resSource = "build profile (config.ini carried no resource version)";
        }

        string stcVersion = facts.StcVersion.Length > 0 ? facts.StcVersion : "1229935";
        string stcSource = facts.StcVersion.Length > 0 ? facts.StcSource : "build profile (Table\\version.txt unreadable)";

        var env = new List<string>
        {
            "set \"HTTPS_PROXY=\"",
            "set \"HTTP_PROXY=\"",
            "set \"ALL_PROXY=\"",
            $"set ELMO_CLIENT_VERSION={facts.GameClientVersion}.0.0",
            $"set ELMO_GAME_CLIENT_VERSION={facts.GameClientVersion}",
            $"set ELMO_STC_VERSION={stcVersion}",
            $"set ELMO_CODE_RES_VERSION={facts.CodeResVersion}",
            $"set ELMO_RES_VERSION={resVersion}",
            $"set ELMO_BINARY_VERSION={facts.GameClientVersion}.3378",
        };

        // Must-update thresholds stay per family: 0 means "no update required", which HaoPlay needs outright
        // (a newer advertised version hands the client off to Steam), while the Darkwinter values are below what
        // its client already holds, so they never fire either.
        if (haoplay)
        {
            env.AddRange(new[]
            {
                "set ELMO_MUST_UPDATE_CLIENT=0",
                "set ELMO_MUST_UPDATE_BIN=0",
                "set ELMO_MUST_UPDATE_STC=0",
            });
        }
        else
        {
            env.AddRange(new[]
            {
                "set ELMO_MUST_UPDATE_CLIENT=15368.29578",
                "set ELMO_MUST_UPDATE_BIN=3378",
                "set ELMO_MUST_UPDATE_STC=1212472",
            });
        }

        log($"client {facts.GameClientVersion} ({facts.ClientSource}) · code-res {facts.CodeResVersion} " +
            $"({facts.CodeResSource}) · tables {stcVersion} ({stcSource}) · resources {resVersion} ({resSource})");
        env.Add("set ELMO_RES_CDN=https://gf2-us-cdn.sunborngame.com/prod");
        env.Add("set ELMO_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod");

        // The server clock is pinned, not read from the host: the banner schedule and every doll's release gate
        // are a real calendar, and this server serves them at a fixed point (2027-02-01 12:00 UTC — four days
        // past Cecilia 1082's gate, so she exists in the refitting room). The dev script always set this; the
        // generated script did not, so a release ran on the host's clock and every banner outside today's
        // windows was closed. ELMO_SERVER_TIME=0 restores the host clock.
        env.Add($"set ELMO_SERVER_TIME={ServerClockPin}");

        // P539: without this the second featured doll of a banner is not in the pool at all (see SecondUp).
        env.Add($"set ELMO_SECOND_UP={SecondUp}");

        // P551: point the server at the client's own gacha table. The rail is drawn from the client's copy and a
        // banner outside its window is not drawn even when named (P379), so both halves must read the same
        // windows — the ones "Extend banner windows" reopens. Without this the server reads the payload copy,
        // which a table-set download replaces, and the two drift apart again.
        // Six region folders ship a GachaData.bytes (us, intl, jp, kr, tw, vn). The client draws the one for the
        // region its launcher names — Darkwinter standalone is `us`, HaoPlay's config.ini says `server_region=intl`
        // — so prefer that folder (P556) and fall back to `us`, then to whatever exists.
        IReadOnlyList<string> gachaTables = ClientGachaTables(game.Path);
        string region = facts.Region.Length > 0 ? facts.Region : (haoplay ? "intl" : "us");
        string? clientGacha = gachaTables.FirstOrDefault(path => path.Contains(
                                  $"{Path.DirectorySeparatorChar}{region}{Path.DirectorySeparatorChar}",
                                  StringComparison.OrdinalIgnoreCase))
                              ?? gachaTables.FirstOrDefault(path => path.Contains(
                                  $"{Path.DirectorySeparatorChar}us{Path.DirectorySeparatorChar}",
                                  StringComparison.OrdinalIgnoreCase))
                              ?? gachaTables.FirstOrDefault();
        if (clientGacha is not null) env.Add($"set ELMO_GACHA_TABLE={clientGacha}");

        env.Add($"set RUST_LOG=Information");
        env.Add($"cd /d \"{InstallRoot}\"");
        env.Add($"{ServerExe}");

        File.WriteAllLines(cmdPath, env);
        log($"run-server.cmd written — {facts.GameClientVersion}, table set {stcVersion}, resource {resVersion}");
        return new StepResult(true, "launch script written");
    }

    // ---- process control -----------------------------------------------------------------

    public Process? Server { get; private set; }

    public StepResult StartServer(Action<string> log)
    {
        if (Server is { HasExited: false }) return new StepResult(true, "server already running");

        // P550: never spawn a second instance over a live one. It binds nothing, but it runs EnsureTables() first,
        // which rewrites Resources\Tables when the version moves — and the running server dies mid-session.
        if (IsServerUp(GamePort))
        {
            log($"a server is already listening on {GamePort} — not starting another");
            return new StepResult(true, $"server already running (port {GamePort} is busy)");
        }

        // A portable PostgreSQL does not run as a Windows service — it must be up before the server is.
        if (PostgresPortable.IsInstalled)
        {
            (bool pgOk, string pgMessage) = PostgresPortable.EnsureRunning(LoadPort() ?? 5432);
            log($"portable PostgreSQL: {pgMessage}");
            if (!pgOk) return new StepResult(false, pgMessage);
        }

        string script = Path.Combine(InstallRoot, "run-server.cmd");
        if (!File.Exists(script)) return new StepResult(false, "run-server.cmd is missing");

        Directory.CreateDirectory(Path.Combine(InstallRoot, "logs"));
        string logFile = Path.Combine(InstallRoot, "logs", "server.log");

        var info = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{script}\" > \"{logFile}\" 2>&1\"",
            WorkingDirectory = InstallRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        Server = Process.Start(info);
        log($"server started (pid {Server?.Id}), log: {logFile}");
        return new StepResult(true, "server starting");
    }

    public StepResult LaunchGame(GameInstall game, Action<string> log)
    {
        string launcher = Path.Combine(game.Path, LauncherExe);
        if (!File.Exists(launcher))
            return new StepResult(false, $"{LauncherExe} is not deployed in {game.Path}");

        // The client enforces a single instance of itself: starting a second copy is what produced the
        // game's "Another instance is already running" dialog. Never launch on top of a live one.
        if (RunningFrom("GF2_Exilium", game.Path))
            return new StepResult(false, "the game is already running");

        if (RunningFrom("launcher", game.Path))
            return new StepResult(false, "the patcher is already starting the game");

        Process.Start(new ProcessStartInfo
        {
            FileName = launcher,
            WorkingDirectory = game.Path,
            UseShellExecute = true,
        });
        log($"launcher started from {game.Path}");
        return new StepResult(true, "game launching");
    }

    /// <summary>
    /// Every gacha table inside a game folder:
    /// <c>&lt;game&gt;\GF2_Exilium_Data\LocalCache\Data\Table\&lt;region&gt;\GachaData.bytes</c>. The Procurement
    /// rail is drawn from this file, so its windows are what decides which banners exist at all
    /// (`docs/gacha-and-banners.md` §1). One per region folder, normally just `us`.
    /// </summary>
    public static IReadOnlyList<string> ClientGachaTables(string gameFolder)
    {
        string table = Path.Combine(gameFolder, "GF2_Exilium_Data", "LocalCache", "Data", "Table");
        if (!Directory.Exists(table)) return [];

        return Directory.GetFiles(table, "GachaData.bytes", SearchOption.AllDirectories);
    }

    /// <summary>
    /// Extend every banner window in the client's gacha table to the pinned clock (P551).
    /// </summary>
    /// <remarks>
    /// This used to be `scripts/patch-gacha-window.py`, run by hand after every client update — the reason the
    /// rail reverted to retail's live set "again and again". The rule the port keeps: only timestamps move, in
    /// place, at their original width, so no record ever shifts.
    /// </remarks>
    public StepResult RefreshBanners(string gameFolder, Action<string> log)
    {
        IReadOnlyList<string> tables = ClientGachaTables(gameFolder);
        if (tables.Count == 0) return new StepResult(false, @"no GachaData.bytes under LocalCache\Data\Table");

        int live = 0, before = 0, changed = 0, failures = 0;
        foreach (string table in tables)
        {
            GachaWindowPatcher.Report report = GachaWindowPatcher.Patch(table, years: 2, ServerClockPin);
            log($"banners: {Path.GetFileName(Path.GetDirectoryName(table))}/{Path.GetFileName(table)} — {report.Message}");
            if (!report.Ok) failures++;

            before += report.LiveBefore;
            live += report.LiveAfter;
            changed += report.Changed;
        }

        if (failures == tables.Count)
            return new StepResult(false, $"none of the {tables.Count} gacha tables could be patched — close the game and retry");

        return changed == 0
            ? new StepResult(true, $"{live} banners live across {tables.Count} region table(s) — nothing to extend")
            : new StepResult(true,
                $"banners: {before} live → {live} live across {tables.Count} region table(s) ({changed} windows extended)");
    }

    /// <summary>The table set this release bundles (`payload\Tables	ables-*.zip`), or null.</summary>
    public string? BundledTableVersion
    {
        get
        {
            string dir = Path.Combine(PayloadRoot, "Tables");
            if (!Directory.Exists(dir)) return null;
            string? zip = Directory.GetFiles(dir, "tables-*.zip").FirstOrDefault();
            return zip is null ? null : Path.GetFileNameWithoutExtension(zip)["tables-".Length..];
        }
    }

    /// <summary>True when the game is running from the remembered folder — the panel must not shut the server down then.</summary>
    public static bool GameRunning()
    {
        string? folder = LoadLastFolder();
        return folder is not null && RunningFrom("GF2_Exilium", folder);
    }

    /// <summary>True when a process of that name runs with its image inside the game folder.</summary>
    private static bool RunningFrom(string processName, string folder)
    {
        foreach (Process process in Process.GetProcessesByName(processName))
        {
            try
            {
                string? image = process.MainModule?.FileName;
                if (image is not null && image.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch
            {
                // Another user's process, or exited between enumeration and inspection.
            }
        }

        return false;
    }

    public static bool IsServerUp(int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(IPAddress.Loopback, port);
            return task.Wait(TimeSpan.FromMilliseconds(400)) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Waits until the game server accepts a connection on <paramref name="port"/>, or the timeout expires.
    /// </summary>
    /// <remarks>
    /// P547: "Launch game" used to start the client whatever the server was doing. On a first start — which runs the
    /// database migrations and can take a minute or more — the client came up with nothing to talk to and closed
    /// itself, which reads as "the client disappeared". The panel now waits for the port before launching.
    /// </remarks>
    public static bool WaitForServer(int port, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (IsServerUp(port)) return true;
            Thread.Sleep(500);
        }

        return IsServerUp(port);
    }
}
