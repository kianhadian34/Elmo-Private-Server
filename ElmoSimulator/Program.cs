using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography.X509Certificates;
using Newtonsoft.Json;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer;
using ElmoSimulator.GameServer.Services;
using ElmoSimulator.Command;
using ElmoSimulator.SDKServer;
using ElmoSimulator.Common.Table;
using Serilog;
using System.Net;
using System.Net.Sockets;


namespace ElmoSimulator
{
    internal static class Program
    {
        public static void Main(string[] args)
        {
            Log.Logger = new LoggerConfiguration()
                .WriteTo.Console()
                .CreateBootstrapLogger();

            try
            {
                Console.WriteLine(@"
                                                                               
                                                                               
                                                                               
 _   _ _____ ____  ____  _                 _       _                  
| \ | |_   _|  _ \/ ___|(_)_ __ ___  _   _| | __ _| |_ ___  _ __      
|  \| | | | | |_) \___ \| | '_ ` _ \| | | | |/ _` | __/ _ \| '__|     
| |\  | | | |  _ < ___) | | | | | | | |_| | | (_| | || (_) | |        
|_| \_| |_| |_| \_\____/|_|_| |_| |_|\__,_|_|\__,_|\__\___/|_|        
                                                                               
                                         


");
                Log.Information("Starting host...");

                var builder = WebApplication.CreateBuilder(args);

                builder.Host.UseSerilog((ctx, services, cfg) => cfg
                    .ReadFrom.Configuration(ctx.Configuration)
                    .WriteTo.Console());

                // Catch captive-dependency mistakes (scoped resolved from root) in dev.
                builder.Host.UseDefaultServiceProvider((ctx, opt) =>
                {
                    opt.ValidateScopes = ctx.HostingEnvironment.IsDevelopment();
                    opt.ValidateOnBuild = ctx.HostingEnvironment.IsDevelopment();
                });

                builder.Services.Configure<KestrelServerOptions>(o => o.AllowSynchronousIO = true);

                // TLS: the client validates against the Windows root store (goon-patcher installs no
                // bypass), so the listener has to present the CN=127.0.0.1 certificate carrying
                // SAN IP:127.0.0.1 — Kestrel's dev cert is SAN DNS:localhost only and the client refuses it.
                // Kestrel ignores Kestrel:Certificates:* when the endpoints come from Kestrel:EndPoints, so
                // the certificate is attached here instead of through configuration.
                string? tlsThumbprint = builder.Configuration["Tls:Thumbprint"];
                if (!string.IsNullOrWhiteSpace(tlsThumbprint))
                {
                    using var tlsStore = new X509Store(StoreName.My, StoreLocation.CurrentUser);
                    tlsStore.Open(OpenFlags.ReadOnly);

                    X509Certificate2Collection found = tlsStore.Certificates.Find(
                        X509FindType.FindByThumbprint, tlsThumbprint, validOnly: false);

                    if (found.Count == 0 || !found[0].HasPrivateKey)
                    {
                        Log.Fatal("TLS: certificate {Thumbprint} not found (or has no private key) in CurrentUser/My",
                            tlsThumbprint);
                        throw new InvalidOperationException($"TLS certificate {tlsThumbprint} is not usable.");
                    }

                    X509Certificate2 serverCertificate = found[0];
                    builder.Services.Configure<KestrelServerOptions>(o => o.ConfigureHttpsDefaults(
                        https => https.ServerCertificate = serverCertificate));

                    Log.Information("TLS: serving {Subject} (SAN {San}), expires {Expires:yyyy-MM-dd}",
                        serverCertificate.Subject,
                        serverCertificate.Extensions
                            .OfType<X509SubjectAlternativeNameExtension>()
                            .Select(e => e.Format(false))
                            .FirstOrDefault() ?? "(none)",
                        serverCertificate.NotAfter);
                }

                // ---- shared data layer (EF Core + Postgres) ----
                builder.Services.AddDataLayer(builder.Configuration);

                // ---- HTTP side: SDK login/config ----
                builder.Services.AddSdkServer();

                // ---- table loader: protobuf .bytes file loading + caching ----
                builder.Services.AddTableService();

                // ---- TCP side: the main game server (hosted background service) ----
                builder.Services.AddGameServer();

                // ---- Command system: attribute-driven commands from console & in-game chat ----
                builder.Services.AddCommandSystem();

                // P553: "is the clock actually pinned?" cost a session of guessing. Say it once, in UTC, with the
                // source, before anything else can fail.
                Log.Information("clock: {Now:yyyy-MM-dd HH:mm} UTC (ELMO_SERVER_TIME={Pin})",
                    DateTimeOffset.FromUnixTimeSeconds(ElmoSimulator.Common.Utils.StaticConfig.ServerTimeUnix).UtcDateTime,
                    Environment.GetEnvironmentVariable("ELMO_SERVER_TIME") ?? "unset — host clock");

                var app = builder.Build();

                // P550: EnsureTables() rewrites Resources\Tables when the version moves, and it runs BEFORE the
                // listeners bind — so a second instance launched on top of a live one deleted the tables out from
                // under the running server (the client then lost its socket and closed). The listeners are the
                // instance-exclusivity check, and it has to happen before any table or database work.
                var ports = new List<int> { app.Configuration.GetValue("GameServer:Port", 7001) };
                foreach (IConfigurationSection endpoint in app.Configuration.GetSection("Kestrel:EndPoints").GetChildren())
                {
                    if (Uri.TryCreate(endpoint["Url"], UriKind.Absolute, out Uri? uri)) ports.Add(uri.Port);
                }

                foreach (int port in ports.Distinct())
                {
                    if (IsListening(port))
                    {
                        Log.Fatal("port {Port} is already in use — another ElmoSimulator server is running; " +
                                  "refusing to start a second instance", port);
                        Environment.ExitCode = 2;
                        return;
                    }
                }

                // Probe (P555): what the accounts actually own, so "skin locked" can be checked against ownership
                // instead of guessed. Not part of a normal run; exits immediately.
                // --grant-costumes: run the login grant once and report what it inserted. Same services, same
                // difference — used to prove P555 without a client and to hand the operator a single command.
                if (args.Contains("--grant-costumes"))
                {
                    using var scope = app.Services.CreateScope();
                    var costumes = scope.ServiceProvider.GetRequiredService<ElmoSimulator.GameServer.Services.ICostumeService>();
                    var db = scope.ServiceProvider.GetRequiredService<ElmoSimulator.Database.Core.ElmoSimulatorDbContext>();
                    foreach (uint uid in db.Accounts.Select(a => a.Uid).ToList())
                    {
                        int before = db.Costumes.Count(c => Microsoft.EntityFrameworkCore.EF.Property<uint>(c, "AccountUid") == uid);
                        costumes.AddAllCostumes(uid);
                        int after = db.Costumes.Count(c => Microsoft.EntityFrameworkCore.EF.Property<uint>(c, "AccountUid") == uid);
                        Console.WriteLine($"uid {uid}: costumes {before} -> {after} (+{after - before})");
                    }
                    return;
                }

                if (args.Contains("--dump-costumes"))
                {
                    using var scope = app.Services.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<ElmoSimulator.Database.Core.ElmoSimulatorDbContext>();
                    var rows = db.Costumes.Select(r => new
                    {
                        Uid = Microsoft.EntityFrameworkCore.EF.Property<uint>(r, "AccountUid"),
                        r.CostumeId,
                    }).ToList();
                    var byAccount = rows.GroupBy(r => r.Uid)
                        .Select(g => new { uid = g.Key, count = g.Count(), ids = g.Select(r => r.CostumeId).OrderBy(i => i).ToList() })
                        .ToList();
                    Console.WriteLine($"accounts with costumes: {byAccount.Count}");
                    foreach (var a in byAccount)
                    {
                        var interesting = a.ids.Where(i => i is >= 534120 and <= 534140 or >= 1107900 and <= 1108300).ToList();
                        Console.WriteLine($"  uid {a.uid}: {a.count} costumes | near ids: {string.Join(",", interesting)}");
                    }
                    return;
                }

                app.Services.GetRequiredService<ITableService>().EnsureTables();

                // P489: resolve every doll's Imagoform core at boot, so a name mismatch between `CoreData`'s icons and
                // `GunData.en_name` is visible in the log (with the unresolved dolls named) instead of leaving a stale
                // core on the row until someone opens the doll's pattern screen.
                RemouldingDefaults.WarmUp(app.Services.GetRequiredService<ITableService>());

                // app.Services.GetService<ITableService>().DumpAllJsonToFile();
                //List<GunData> gunData = app.Services.GetService<ITableService>().GetTable<GunData>();

                app.UseSerilogRequestLogging();
                app.UseAuthorization();
                app.MapControllers();

                app.Run();
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Host terminated unexpectedly");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }

        /// <summary>
        /// True when something is already accepting connections on a loopback port. Used before any table or
        /// database work so a second instance cannot disturb a live one (P550).
        /// </summary>
        private static bool IsListening(int port)
        {
            try
            {
                using var client = new TcpClient();
                Task connect = client.ConnectAsync(IPAddress.Loopback, port);
                return connect.Wait(400) && client.Connected;
            }
            catch
            {
                return false;
            }
        }
    }
}