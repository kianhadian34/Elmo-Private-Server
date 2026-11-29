using Google.Protobuf;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Utils;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class GuildHandler : GuildHandlerBase
    {
        public override void HandleGuildInfo(CS_GuildInfo request, Connection connection)
        {
                     connection.Send(new SC_GuildInfo
            {
                EGACCPJBFAD = new OJHDHMDKIEK
                {
                    Id = 123123,
                    Name = "ElmoSimulator",
                    // Retail's own numbers, from the growth-data capture: level 28, exp 977480. Ours were
                    // 23 / 32, i.e. a large level with a near-zero exp — the client computes the bar as
                    // exp minus the level's base, which rendered "Lv.8  -316528 / 172800" (P507).
                    Level = 28,
                    NLDDNFLPMNI = "elmosimulator",
                    Exp = 977480,
                    NEDCICLLAGJ = 0,
                    CPAHOGDFLFH = 3,
                    NDIFIFKGALK = 4,
                    // f11 is a timestamp in retail (1793562947 = 2026-11-01), not the guild id; we were
                    // sending 123123 here, which is the id from f1.
                    PBMLPPJBCHN = StaticConfig.ServerTimeUnix,
                    GBJBCGBOMAC = "elmosimulator",
                    FFFHMCINLBK = false,
                    FAIMMOELGOE = 0,
                    IDBBNMIDLAE = { 3, 4, 10 },
                    DMBCJBNCGPE = { 14, 11, 17, 18, 15 },
                    FKMGNLFONKO = 1,
                    LBCCLINKDMP = 0,
                },
                QuestId = 10001,
                MDDICHKNEPE = false,
                SeasonId = 10033,
                ONBCNAAHJMA = 60,
            });
        }

        public override void HandleGetGuildBattleMissionInfo(CS_GetGuildBattleMissionInfo request, Connection connection)
        {
            // The event screen polls this once a second until it gets a record it accepts — an empty reply or
            // one carrying only the season id keeps the poll going and leaves the banner printing
            // "Gunsmoke Frontline will open in" with no value (P507).
            // Mirror retail's own record byte for byte, from the growth-data capture (53 B):
            //   f1 season_id 10033, f2 2, f3 35751, f4 1045998, f5 = 1..16, f6 = 1..20
            // Answering only f1 (or nothing) leaves the client polling once a second and printing
            // "Gunsmoke Frontline will open in" with no value — the record is what carries the season's
            // dates, boss and phase types (P507). f2 = 2 matches the two phase types on season 33
            // (Corrosion + Hydro), and 10033 is season 33 in this event's 10000 + n numbering.
            SC_GetGuildBattleMissionInfo reply = new()
            {
                SeasonId = 10033,
                IOLHEKBEICG = 2,
                LOBPPGFMEDH = 35751,
                DPLLIJABLHM = 1045998,
            };

            for (uint i = 1; i <= 16; i++) reply.PDECLNCELBO.Add(i);
            for (uint i = 1; i <= 20; i++) reply.OBGPLFLAPIO.Add(i);

            connection.SendAutoEncrypted(reply);
            Log.Information("GuildBattleMissionInfo: retail-shaped season 10033 (boss {Boss}, phases {Phases}, {D1}/{D2} day entries)",
                reply.LOBPPGFMEDH, reply.IOLHEKBEICG, reply.PDECLNCELBO.Count, reply.OBGPLFLAPIO.Count);
        }
        public override void HandleGuildMemberList(CS_GuildMemberList request, Connection connection)
        {
            connection.Send(29, new SC_GuildMemberList
            {
                LLEPAHIHEBE =
                {
                    new IOFPLLMGFNF
                    {
                        PBJAABKNKAP = new BinaryUser
                        {
                            Data = new User
                            {
                                Uid = 1,
                                Name = "elmosimulator",
                                Level = 60,
                                Sex = Sex.Female,
                                Birthday = 1221,
                                Portrait = 21208,
                                Status = new User.Types.LoginStatus
                                {
                                    LoginTime = 123123,
                                    LogoutTime = 123123,
                                    SyncTime = 12313,
                                },
                                GuildId = 12312313,
                                GuildName = "elmosimulator",
                                Title = 23093,
                                Medal = 22057,
                                MaxStage = 10865,
                                AchievementLevel = 123123,
                                CreatTime = 123123,
                                GunNum = 59,
                                PortraitFrame = 24153,
                                Assistants =
                                {
                                
                                },
                                BKIPIIMKNCF = 3,
                                JNLHINHBEIE = 4,
                                IDMOCOHNLDO = new User.Types.JMMLGEDCIGB
                                {
                                    JBMNHBBGAHP = true,
                                    OHPHNKCEGCM = 1162,
                                    GPJEDMDBIIJ = 40,
                                },
                                MPDCKNHELFH = (POAMOPPDEJC)16,
                                DKCAABLJBND = new IHNPFJGBPJB
                                {
                                    FEPOFIOMNDB = 1312313,
                                    KKLABAKPAPI = 0.899999976f,
                                },
                                HEEDJKIDCLI = new User.Types.KEKFMLHLAMN
                                {
                                    EPCCANNLACO = 26,
                                    GPJEDMDBIIJ = 120,
                                },
                                LPLPBLGJMEG = CFOOAELCKKF.BriefVersionJiangyu,
                                BPCOAAEMFIB = 1846,
                            }.ToByteString(),
                        },
                        DAGBCMOABEA = (BLPACHOMKPJ)1,
                        INFMFKJFNBA = 310,
                        DPJNCPIHBFF = 123123,
                        KLHLMGPNKOP = 800,
                        GPFONDGMFDM = 8000,
                        Uid = 13123123,
                        BJDMOBCMDAB = 123123123,
                        GDBJIKKMKFD = 10001,
                        BLLPHFJICKN = 0,
                        JMLAJJFAGLH = 0,
                    },
                },
                PEFCJOKNJCN = 123,
            });
        }
        /// <summary>
        /// The Supply tab list — and therefore the screen that hosts Target Study (P321).
        /// </summary>
        /// <remarks>
        /// This handler used to return without sending anything, so the client waited on a reply that never came and
        /// the Supply screen rendered black. The entries below are the eight supply rows the client's own
        /// `GuildSupplyCData` table carries (5 categories × 5 tiers: 801001 … 900005). An earlier attempt used the
        /// dorm/expedition `SupplyData` ids; retail's entries name guild-supply rows, so that was the wrong table.
        /// <para>
        /// **Provisional:** the captured retail session lists per-player supply *instances* (`stc_id` 804001,
        /// 801005 …) whose provenance is not decoded yet, so these ids are the table's, not retail's. The point of
        /// this reply is that the message is answered at all; if the screen still fails to draw, the instance ids are
        /// the next thing to decode.
        /// </para>
        /// </remarks>
        public override void HandleGetGuildSupplyList(CS_GetGuildSupplyList request, Connection connection)
        {
            if (connection.Account is null) return;

            SC_GetGuildSupplyList reply = new();
            // `GuildSupplyCData` rows (25 = 5 categories × 5 tiers), which is the table retail's entries name.
            uint[] supplies = [801001, 801002, 801003, 801004, 801005,
                               802001, 802002, 802003, 802004, 802005,
                               803001, 803002, 803003, 803004, 803005,
                               804001, 804002, 804003, 804004, 804005,
                               900001, 900002, 900003, 900004, 900005];
            long expires = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();

            ulong id = 1;
            foreach (uint stc in supplies)
            {
                reply.GIFBPKDGGIP.Add(new INILBFILAEL
                {
                    Id = id++,
                    StcId = stc,
                    MLHIMAFLHAP = expires,
                    MNGOJACDAEN = true,
                });
            }

            Log.Information("GetGuildSupplyList: uid {Uid} -> {Count} supply entr(ies)", connection.Account.Uid, supplies.Length);
            connection.Send(reply);
        }

        public override void HandleGuildApplyList(CS_GuildApplyList request, Connection connection)
        {

        }

        public override void HandleGetGuildScoreRank(CS_GetGuildScoreRank request, Connection connection)
        {
          
        }
    }
}
