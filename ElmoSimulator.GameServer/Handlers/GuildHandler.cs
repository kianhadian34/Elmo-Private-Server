using Google.Protobuf;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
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
                    Level = 23,
                    NLDDNFLPMNI = "elmosimulator",
                    Exp = 32,
                    NEDCICLLAGJ = 0,
                    CPAHOGDFLFH = 3,
                    NDIFIFKGALK = 4,
                    PBMLPPJBCHN = 123123,
                    GBJBCGBOMAC = "elmosimulator",
                    FFFHMCINLBK = false,
                    FAIMMOELGOE = 0,
                    IDBBNMIDLAE = { 3, 4, 10 },
                    DMBCJBNCGPE = { 14, 11, 17, 18, 15 },
                    FKMGNLFONKO = 1,
                    LBCCLINKDMP = 0,
                },
                QuestId = 10004,
                MDDICHKNEPE = false,
                SeasonId = 10032,
                ONBCNAAHJMA = 60,
            });
        }

        public override void HandleGetGuildBattleMissionInfo(CS_GetGuildBattleMissionInfo request, Connection connection)
        {
         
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
