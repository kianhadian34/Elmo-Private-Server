using Google.Protobuf;
using Newtonsoft.Json;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Protocol;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Services;
using ElmoSimulator.GameServer.Services;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.Common.Table;
using Serilog;
using ElmoSimulator.Common.Manager;
using ElmoSimulator.Common.Utils;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class LoginHandler(
        IInventoryService inventoryService,
        IAccountService accountService,
        ITableService tableService,
        ElmoSimulatorDbContext db
        ) : LoginHandlerBase
    {
        /// <summary>
        /// The Commander (account) level advertised to the client — `PlayerLevelData` has rows 1…60.
        /// </summary>
        /// <remarks>
        /// Sent twice on purpose: `User.level` inside `SC_Login` is the profile value, while feature gates read
        /// `SC_LevelUp` (10101). They must agree, or the profile shows one level and every "requires Commander
        /// Level N" check evaluates another.
        /// </remarks>
        private const uint CommanderLevel = 60;

        /// <summary>
        /// Materials a fresh account needs to actually use the systems we implement: the neural-expansion
        /// Stock Boost Bars (T1-T7, item 8328-8334) and Analysis Blueprints (8301, the weapon level-up cost).
        /// Counts are deliberately generous - this is a private server, not an economy.
        /// </summary>
        private static readonly (uint ItemId, int Count)[] StarterItems =
        [
            (8328, 9999), (8329, 9999), (8330, 9999), (8331, 9999), (8332, 9999), (8333, 9999), (8334, 9999),
            (8301, 50000),
        ];

        public override void HandleLogin(CS_Login req, Connection connection)
        {
            var session = PlayerSessionManager.Instance.GetSession(req.Token);
            if (session == null)
            {
                Log.Warning("Invalid or expired token during login.");
                return;
            }

            connection.Session = session;

            var account = accountService.GetByUid(session.Uid);
            if (account == null)
            {
                Log.Warning("Account not found for uid {Uid}.", session.Uid);
                return;
            }

            connection.Account = account;

            // Every account owns every costume (P154). Option 1 of the two ways to obtain them: the
            // shop path needs the store wired, this needs one insert per costume and an SC_Index flag.
            // Runs only when the account is short, so it is a single count on a normal login.
            if (Environment.GetEnvironmentVariable("ELMO_ALL_COSTUMES") != "0")
            {
                // P555: this used to run only when `owned < CostumeData.Count`. The count is not the population
                // that matters — the account owns the union of CostumeData ids AND every id a doll lists in
                // GunData.f39, so `owned` (177 here) exceeded `CostumeData.Count` (53) and the grant was skipped
                // on every login. Anything added to GunData afterwards — Asteria 1080 and Cecilia 1082 list
                // 1108000/1108001 and 1108200/1108201 — was therefore never granted: the outfit renders locked
                // with a price tag because the account does not own the id the client asks about.
                // AddAll inserts only what is missing, so calling it every login is a set difference, not work.
                int owned = inventoryService.GetPlayerInventory<CostumeEntity>(account.Uid).Length;
                inventoryService.AddAll<CostumeEntity>(account.Uid);
                int after = inventoryService.GetPlayerInventory<CostumeEntity>(account.Uid).Length;

                if (after != owned)
                {
                    Log.Information("Login: granted {Added} missing costume(s) to uid {Uid} ({Before} -> {After})",
                        after - owned, account.Uid, owned, after);
                }

                // Accessories are a separate inventory: the "Costume Accessories" grid (Headwear / Top /
                // Legwear) is fed by CostumePartData, not by the costume grant. Without this the outfit is
                // owned but every accessory under it stays padlocked (P155).
                int ownedParts = inventoryService.GetPlayerInventory<CostumePartEntity>(account.Uid).Length;
                inventoryService.AddAll<CostumePartEntity>(account.Uid);
                int partsAfter = inventoryService.GetPlayerInventory<CostumePartEntity>(account.Uid).Length;

                if (partsAfter != ownedParts)
                {
                    Log.Information("Login: granted {Added} missing costume accessory(ies) to uid {Uid} ({Before} -> {After})",
                        partsAfter - ownedParts, account.Uid, ownedParts, partsAfter);
                }
            }

            // Starter resources (P220). Granted once per account, keyed on the first id being absent, so a normal
            // login is a single lookup. ELMO_STARTER_ITEMS=0 disables it.
            if (Environment.GetEnvironmentVariable("ELMO_STARTER_ITEMS") != "0")
            {
                ItemEntity[] ownedItems = inventoryService.GetPlayerInventory<ItemEntity>(account.Uid);

                // Skip anything already owned: an insert for an existing (account, item) pair violates the
                // unique index and aborted the whole grant (P220).
                List<uint> granted = [];
                foreach ((uint itemId, int count) in StarterItems)
                {
                    if (ownedItems.Any(owned => owned.ItemId == itemId)) continue;

                    inventoryService.Add<ItemEntity>(account.Uid,
                        new ItemEntity { ItemId = itemId, Count = count, Type = 3 });
                    granted.Add(itemId);
                }

                if (granted.Count > 0)
                {
                    Log.Information("Login: granted {Count} starter item stacks to uid {Uid} ({Items})",
                        granted.Count, account.Uid, string.Join(",", granted));
                }
            }

            // if this is the first login, give player default guns
            // (this is not the correct place to do this, better to be done at tutorial login instead of normal, not implemented yet)
            if (account.Guns.Count == 0)
            {
                //inventoryService.AddAll<GunEntity>(account.Uid);
                List<GunData> gunData = tableService.GetTable<GunData>();
                List<InitItemCsData> initItemData = tableService.GetTable<InitItemCsData>();

                GunData[] defaultGuns = gunData.Where(gun => initItemData.Select(item => item.Id).Contains(gun.Id)).ToArray();

                foreach (var defaultGunData in defaultGuns)
                {
                    inventoryService.Add<GunEntity>(account.Uid, GunService.CreateDefault(defaultGunData, level: 1, tableService));
                }
            }


            Log.Information("CS_Login: " + JsonConvert.SerializeObject(req, Formatting.Indented));

            SC_RecordStatisticUpdate scRecordStatisticUpdate = new SC_RecordStatisticUpdate()
            {
                CHEOLEADCCB = 1,
                MDAIIFCGJMO = 1,
                BCGNJMDFLDG = 0
            };

            SC_Login endgame_acc_scLogin = new()
            {
                User = new User
                {
                    Uid = account.Uid,
                    Name = "elmosimulator",
                    Level = 60,
                    Sex = Sex.Female,
                    Birthday = 101,
                    Portrait = 21089, // avatar PlayerAvatarData
                    PortraitFrame = 24164, // frame HeadFrameData
                    Motto = "aaa",
                    JKOCEOKNAOL = 0,
                    Title = 25000,
                    Medal = 22010,
                    MaxStage = 31065,
                    AchievementLevel = 16843009,
                    CreatTime = 123213123,
                    // Real collection size. This was 55 against an account holding 2 dolls — a number
                    // backed by nothing, which is why the collection UI and the gacha disagreed with
                    // the save. The roster itself is served from the database by GunHandler (CS_Guns).
                    GunNum = (uint)inventoryService.GetPlayerInventory<GunEntity>(account.Uid).Length,
                    MonthCard = { },
                    NewMedal = { 22081, 22082, 22083, 22084 },
                    AchievementNum = { 73, 95, 120, 108, 78 },
                    Status = new User.Types.LoginStatus
                    {
                        Online = false,
                        LoginTime = 1780801750,
                        LogoutTime = 1780801908,
                        SyncTime = 1780802125,
                        Client = 0
                    },
                    Assistant = null,
                    GuildId = 123123,
                    GuildName = "elmosimulator",
                    GuildNextJoinTime = 0,
                    BKIPIIMKNCF = 3,
                    JNLHINHBEIE = 4,
                    COGLOCMDFOH = false,
                    IDMOCOHNLDO = new User.Types.JMMLGEDCIGB() { JBMNHBBGAHP = true, OHPHNKCEGCM = 1162, GPJEDMDBIIJ = 40 },
                    NBGNEBFEPON = "",
                    DELPACHDBFG =
                    {
                
                    },
                    AGMEOHPHANG =
                    {
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11044,
                           GunId = 4134104,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20116453, GunId = 7332824 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10112353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120115353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30111353, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10523,
                           GunId = 4134085,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20113453, GunId = 7332345 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10112353, GunId = 7231355 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120116353, GunId = 6315664 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30116353, GunId = 6313484 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10002,
                           GunId = 4132084,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20127453, GunId = 6312264 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10126353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120127353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30125353, GunId = 6313514 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11038,
                           GunId = 4134104,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 20117453, GunId = 7332824 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 10115353, GunId = 7331055 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 120117353, GunId = 7335814 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 30115353, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 11044,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10333,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 10333,
                           GunId = 0,
                           Mods =
                           {
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 },
                               new User.Types.BJDIMMICNPG { FNKBBPNGFBC = 0, GunId = 0 }
                           },
                           BreakTimes = 1
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 0,
                           GunId = 0,
                           Mods = {}
                       },
                       new User.Types.DBECHFOOJOO
                       {
                           WeaponId = 0,
                           GunId = 0,
                           Mods = {}
                       }
                    },
                    MPDCKNHELFH = (POAMOPPDEJC)16,
                    KPGENCJDIFM =
                    {
                          false,
                          false,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true,
                          true
                    },
                    OAIMENKAOEO = 25001,
                    OBMLMKKHBIA = new LAHOFDCJGEM()
                    {
                        NBONFIHFCBE =
                        {
                            1647247360,
                            1645478144,
                            1638859520,
                            1640563712,
                            1645678848,
                            1645744386,
                            1649742336,
                            1646723584,
                            1646724352,
                            1645413888,
                            1645545216,
                            1645611008,
                            1645807872,
                            1645873664,
                            1646136064,
                            1646201856,
                            1647447296,
                            1647513088,
                            1647578880,
                            1647710208,
                            1647841282,
                            1647907330,
                            1648300800,
                            1648366592
                        },
                        FJFCNNNPACN = 1335002,
                        ELANFNLJCFM = 1335101
                    },
                    DKCAABLJBND = new IHNPFJGBPJB()
                    {
                        FEPOFIOMNDB = 1780963200,
                        KKLABAKPAPI = 0.9f
                    },
                    HEEDJKIDCLI = new User.Types.KEKFMLHLAMN()
                    {
                        EPCCANNLACO = 26,
                        GPJEDMDBIIJ = 120
                    },
                    LPLPBLGJMEG = 0,
                    BPCOAAEMFIB = 2294,
                    HOLPILIHFIK = 0,
                    PMJNEPPFAKF = null
                },
                NormalGacha = 0,
                SimCombat = { },
                BroadcastSign = "",
                PrivateSign = "0",
                CliResCropty = "abcdefghabcdefgh",
                Status = UserStatus.StatusNormal,
                DzStatus = LIJEDJGNKBD.Types.Status.Normal,
                OFLLLHEJEDO = 8,
                JNJEOPFIHJP = true,
                DHMOAKCALLG = ""
            };

            SC_ActivityBackDailyRefresh scActivityBackDailyRefresh = new SC_ActivityBackDailyRefresh()
            {
                Info = new IGHEKKLGNLA()
                {
                    IAPDLJKLLNM = 1,
                    OpenTime = 1779500060,
                    HNAKPBEGGFK = 3,
                    HPABIPEOBKN = 1779518860,
                    IEHFGOMCBCN = false,
                    CJOINHJCPII = 0,
                    CheckinDone = false,
                    Version = 2,
                            ANGHCINLCJO = new OCLANMMGEGA()
                    {
                        Type = IFIMADGKJOO.Normal,
                        Level = 0,
                        LMNBPEBDCKG = { },
                        IMMBMDAPFEN = { },
                    },
                },
            };
            SC_Login scLogin = new SC_Login()
            {
                User = new User()
                {
                    Uid = 2225766,
                    Name = "kebjgw",
                    Level = 60,
                    Sex = Sex.Female,
                    Birthday = 101,
                    Portrait = 21999,
                    PortraitFrame = 0,
                    Motto = "",
                    JKOCEOKNAOL = 0,
                    Title = 23001,
                    Medal = 22001,
                    MaxStage = 10110,
                    AchievementLevel = 16843009,
                    CreatTime = 1703592104,
                    GunNum = 4,
                    MonthCard = { },
                    Status = new User.Types.LoginStatus()
                    {
                        Online = false,
                        LoginTime = 1779501594,
                        LogoutTime = 1779501613,
                        SyncTime = 1779501613,
                        Client = 0,
                    },
                    Assistant = null,
                    GuildId = 0,
                    GuildName = "",
                    GuildNextJoinTime = 0,
                    BKIPIIMKNCF = 0,
                    JNLHINHBEIE = 0,
                    COGLOCMDFOH = false,
                    IDMOCOHNLDO = new User.Types.JMMLGEDCIGB()
                    {
                        JBMNHBBGAHP = false,
                        OHPHNKCEGCM = 0,
                        GPJEDMDBIIJ = 0,
                    },
                    NBGNEBFEPON = "",
                    NewMedal = { 22023, 22020, 22019, 22022 },
                    AchievementNum = { 0, 7, 28, 79, 1 },
                    DELPACHDBFG = { },
                    Assistants = { },
                    AGMEOHPHANG =
                    {
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                        new User.Types.DBECHFOOJOO(),
                    },
                    MPDCKNHELFH = (POAMOPPDEJC)16,
                    KPGENCJDIFM =
                    {
                        false,
                        false,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                        true,
                    },
                    OAIMENKAOEO = 0,
                    OBMLMKKHBIA = new LAHOFDCJGEM()
                    {
                        NBONFIHFCBE = { },
                        FJFCNNNPACN = 1335001,
                        ELANFNLJCFM = 1335101,
                    },
                    DKCAABLJBND = null,
                    HEEDJKIDCLI = new User.Types.KEKFMLHLAMN()
                    {
                        EPCCANNLACO = 0,
                        GPJEDMDBIIJ = 0,
                    },
                    LPLPBLGJMEG = 0,
                    BPCOAAEMFIB = 60,
                    HOLPILIHFIK = 0,
                    PMJNEPPFAKF = null,
                },
                NormalGacha = 0,
                SimCombat = { },
                BroadcastSign = "",
                PrivateSign = "0",
                CliResCropty = "abcdefghabcdefgh",
                Status = UserStatus.StatusNormal,
                DzStatus = LIJEDJGNKBD.Types.Status.Normal,
                OFLLLHEJEDO = 8,
                JNJEOPFIHJP = true,
                DHMOAKCALLG = "",
            };

            //scLogin = PcapUtils.GetPacketFromPcap<SC_Login>(MsgId.MsgScLogin, PacketType.RESPONSE);

            SC_Resource scResource = new()
            {
                Res = new Resource()
                {
                    ResourceEx =
                    {
                        0,
                        10555,
                        30919838,
                        0,
                        500,
                        1500,
                        240,
                        3,
                        167,
                        3,
                        260,
                        0,
                        253,
                        35520,
                        0,
                        0,
                        4725,
                        0,
                        0,
                        0,
                        0,
                        0,
                        1800,
                        0,
                        0,
                        12208280,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        1500,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        126,
                        0,
                        4758,
                        0,
                        161605,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        5,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0
                    },
                    StaminaTypeResource =
                    {
                        [101] = new()
                        {
                            RefreshTime = 1779163704,
                            Value = 183
                        },
                        [102] = new()
                        {
                            RefreshTime = 1779163939,
                            Value = 3
                        },
                        [106] = new()
                        {
                            RefreshTime = 1779163939,
                            Value = 5
                        }
                    },

                    MonthCard =
                    {
                    },

                    OFHIHPPKKJP =
                    {
                        [261] = new JIDLNNFNGGF()
                        {
                            TsLimit = new POOPHBNGGBK()
                            {
                                ExpireTime = { 1730214970 }
                            }
                        }
                    }
                }
            };

            scResource.Res.ResourceEx[1] = 123456789;
            scResource.Res.ResourceEx[10] = 123456789;
            scResource.Res.ResourceEx[12] = 123456789;
            scResource.Res.ResourceEx[45] = 123456789;

            // The login value and every later heartbeat must be the same clock, in the same unit:
            // the client gates banner/activity visibility on SC_Sync.timestamp. See StaticConfig.
            SC_Sync scSync = new SC_Sync()
            {
                Timestamp = StaticConfig.ServerTimeUnix,
                ActiveTime = connection.ActiveSeconds,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync = new SC_PlayerStatusCounterSync()
            {
                Num = 8,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 40011 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync2 = new SC_PlayerStatusCounterSync()
            {
                Num = 8,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1581 },
                },
            };
            // The banner prints this number, so log what we send: counter drift was invisible for
            // three phases because nothing recorded it. One entry per served banner, driven by the
            // same list the map is built from, so a new banner cannot be added to one and not the other.
            Dictionary<uint, uint> gachaCountdowns = GachaRules.RemainingFor(db, account.Uid, GachaHandler.ServedBanners);
            Log.Information("Login: gacha countdown for uid {Uid}: {Countdowns}", account.Uid,
                string.Join(", ", gachaCountdowns.Select(kv => $"{kv.Key} -> {kv.Value}")));

            SC_Record scRecord = new SC_Record()
            {
                Gacha = { },
                Exp = { true, true, true, true, true },
                Limit = { },
                Guarantee =
                {
                    // One entry per served banner; the card prints its countdown from this map. The
                    // entries themselves are filled from GachaHandler.ServedBanners immediately after
                    // construction — measured in P145: this map is not the banner registry (advertising
                    // 170001 here still produced a 168001 pull), so it carries counters, nothing else.
                },
                OBJIBOMKEKD = 1,
                NJHKLBALAJA =
                {
                    { 4101, new RecordRoomDetail() { DetailIdx = 1027, State = false } },
                },
            };

            // One guarantee entry per served banner, so the card's "N access(es)" line is right at
            // login instead of reading 0 until the first draw reply fills it (P148).
            foreach ((uint banner, uint remaining) in gachaCountdowns)
                scRecord.Guarantee[banner] = remaining;
            SC_DarkZoneStep1RoomBasicInfo scDarkZoneStep1RoomBasicInfo = new SC_DarkZoneStep1RoomBasicInfo()
            {
                Room = new DarkZoneRoom()
                {
                    RoomStcId = 0,
                    RoomId = 0,
                    MapId = 0,
                    QuestId = 0,
                    DzType = 0,
                    GroupId = 0,
                },
                RecnnFuncType = SC_DarkZoneStep1RoomBasicInfo.Types.RecnnFuncType.Enable,
                OEPFKCENLIK = null,
            };
            SC_HotfixNoticeSync scHotfixNoticeSync = new SC_HotfixNoticeSync()
            {
                MGDPMAGKADP =
                {
                    {
                        1,
                        new NNAJHDNAMOB()
                        {
                            Id = 1,
                            BeginTime = 1774266600,
                            FGBHHHIHBPO = 10,
                            KNENOHBINPG = 0,
                        }
                    },
                    {
                        2,
                        new NNAJHDNAMOB()
                        {
                            Id = 2,
                            BeginTime = 1774266900,
                            FGBHHHIHBPO = 5,
                            KNENOHBINPG = 0,
                        }
                    },
                    {
                        3,
                        new NNAJHDNAMOB()
                        {
                            Id = 3,
                            BeginTime = 1774267140,
                            FGBHHHIHBPO = 1,
                            KNENOHBINPG = 0,
                        }
                    },
                },
            };


            connection.Send(scRecordStatisticUpdate);

            //01 00 00 6A 09 
            connection.SendAutoEncrypted<IMessage>(
                scActivityBackDailyRefresh,
                endgame_acc_scLogin,
                scResource,
                scSync,
                playerStatusCounterSync,
                playerStatusCounterSync2,
                scRecord,
                scDarkZoneStep1RoomBasicInfo,
                scHotfixNoticeSync);

            // The COMMANDER level. `User.level` in SC_Login is the profile value; the level the client actually gates
            // features on — events ("Commander Level 15"), the Remoulding Pattern slot, other unlock checks — comes
            // from `SC_LevelUp` (10101), which is a server PUSH with no request behind it (`MSG_SC_LevelUp` is the only
            // id in that family). This server never sent it, so every "requires Commander Level N" test ran against
            // the client's default while the account read 60 everywhere else.
            connection.Send(new SC_LevelUp { Level = CommanderLevel, Exp = 0 });

            // The Procurement rail is built from the client's own GachaTypeListData -- ten type rows, one
            // marked 不显示, so nine cards appear regardless of what the server sends. SC_GachaList is the
            // only server-side message that names banners at all, and the client never requests it, so it
            // is pushed once here to state which banner this server actually offers.
            // Every banner this server actually offers, from GachaBannerTable (P304). The single hardcoded id that
            // used to be here contradicted the nine cards the client draws from its own GachaTypeListData, and a
            // banner the server never names is a banner the up-selection cannot reach — `CS_GachaSelectUp` was
            // never sent while this list held one id.
            SC_GachaList gachaList = new();
            gachaList.GachaIds.AddRange(GachaHandler.Served.Value);
            connection.Send(gachaList);

            SC_GetGamePlayStatus sCGetGamePlayStatus3 = new SC_GetGamePlayStatus()
            {
                CMOBODHPHOC = new LFBPPCEEHFH()
                {
                    NrtPvpBrief = new OILOODNPDEK()
                    {
                        MMHJJHLFCPA = new NrtPvpSeason()
                        {
                            LevelType = 1,
                            PlanId = 0,
                            LastPlanId = 0,
                            SeasonId = 30034,
                            LastSeasonId = 20137
                        }
                    }
                }
            };
            connection.Send(sCGetGamePlayStatus3);

            SC_PlayerStatusCounterSync playerStatusCounterSync3 = new SC_PlayerStatusCounterSync()
            {
                Num = 0,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1321 },
                },
            };
            SC_GetGamePlayStatus scGetGamePlayStatus2 = new SC_GetGamePlayStatus()
            {
                CMOBODHPHOC = new LFBPPCEEHFH()
                {
                    SocialBrief = new HIFMACANJNL()
                    {
                        FEBHDBIJMDP = false,
                        AKOFNJNGHLA = 0,
                        CNKBOBHDPIB = 0,
                    }
                }
            };

            connection.SendEncrypted(0, playerStatusCounterSync3, scGetGamePlayStatus2);

            SC_MomentFetch scMomentFetch = new SC_MomentFetch()
            {
                KCMDKLFKKGM = { },
                IEKMOJNONDP = 0
            };
            connection.Send(scMomentFetch);

            // Retail *pushes* the roster at login — `SC_Guns` (11101) is the 19th server message of a session,
            // before any counter sync (retail6 capture: 2 doll records, 186 bytes). We only ever answered the
            // client's own request, so any screen that reads the cached roster without asking — the dorm pose
            // list and the Neural Helix both do — had no doll record to evaluate and fell back to showing the
            // level requirement in red.
            SC_Guns roster = new();
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                // Reconcile the keys each doll's activated nodes have already earned (fixed keys → field 42,
                // Common/Expansion → fields 43/44). Idempotent, so an account that activated nodes before this
                // existed converges on its next login instead of carrying empty key lists.
                if (TalentKeyClaims.Apply(tableService, gun)) db.SaveChanges();

                // NTR override: every doll sits at the affinity cap. See `AffinityDefaults`.
                if (AffinityDefaults.Apply(gun)) db.SaveChanges();

                // ...and is covenanted with the player, which is what paints her hand ring and enables the 5 % endowment.
                if (AffinityDefaults.ApplyCovenant(gun)) db.SaveChanges();

                // ...and her Remoulding Pattern is capped (the client gates the slot on `grass_group` existing).
                if (RemouldingDefaults.Apply(gun, tableService)) db.SaveChanges();

                roster.Guns.Add(gun.ToProtoGunCharacter(tableService));
            }

            // The Covenant panel's first requirement is "Hold 1 Covenant Ring", an item the account is given up front.
            if (AffinityDefaults.EnsureCovenantRing(db, connection.Account.Uid)) db.SaveChanges();

            connection.Send(roster);

            // `SC_NewGun` (11102) is how a doll actually ENTERS the client's collection — `SC_Guns` alone is only
            // the list screenshot. Retail pushes one per doll at login (retail6: doll 1024, 60 bytes, a full Gun
            // record) and, by the same mechanism, one whenever a doll is obtained mid-session. Without it a doll
            // exists in the roster but is not a registered collection member, so every per-doll gate — dorm poses,
            // Helix nodes, the level-55 pattern slot — evaluates against a record with level 0 and renders red
            // even for a level-60 doll whose header shows 60/60.
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                connection.Send(new SC_NewGun { Gun = gun.ToProtoGunCharacter(tableService) });
            }

            // The refitting room filters its two tabs on this payload ("player's set"), and the 3.0.5400 client
            // never requests it -- every 2.7 session asked once. Answering only on request therefore left the room
            // with an empty set while SC_Guns said the doll was owned, which is why a freshly pulled doll appeared
            // nowhere (P242). Pushed here on channel 1, the same way the handler replies.
            SC_LobbyGetGunSetting roomSet = LobbyHandler.BuildGunSetting(inventoryService, connection.Account.Uid);
            Log.Information("Login: pushing LobbyGetGunSetting with {Count} doll(s) [{Ids}]",
                roomSet.Guns.Count, string.Join(",", roomSet.Guns.Select(gun => gun.GunId)));
            connection.Send(1, roomSet);

            // ...and the weapons, which retail also enrols separately at login: `SC_NewGunWeapon` (11022) carries a
            // GunWeaponLite and `SC_GunWeaponBelong` (11032) is the `{weapon row id, doll id}` edge (retail6:
            // weapon 6 -> doll 1024). `Gun.weapon_id` (field 62) only references a row; without this pair the client
            // owns a doll pointing at a weapon it has never been told about.
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid))
            {
                connection.Send(new SC_NewGunWeapon { Weapon = weapon.ToProtoWeapon() });
            }

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                if (gun.WeaponId == 0) continue;
                connection.Send(new SC_GunWeaponBelong { Id = gun.WeaponId, GunId = gun.GunId });
            }

            // The attachment store renders a CACHED list and the 3.0.5400 client does not ask for it on every
            // login — a session on 2026-10-30 20:37 sent no `CS_GunWeaponMods` at all, so the screen drew
            // "Own 0/1800 / No Weapon Attachments" with rows sitting in `WeaponMods`. Retail pushes this state
            // repeatedly instead (`steam3.0-target-study.pcap`: 22 emissions of the 1,281-byte list against a
            // single request), so it is pushed here and again at the end of the bundle (P333).
            // **P362: the list only.** This used to enrol every owned attachment with `SC_NewGunWeaponMod` first, which
            // is what collapsed the Lock Plan catalogue to the powers it had just announced. Retail's login sends zero
            // 11062 (`steam9`, `steam6`: 22 × 11061, 0 × 11062). See `PushAttachmentStash`.
            PushAttachmentStash(connection);

            // The client never requests player counters — retail's server pushes them (81 `SC_PlayerCounterSync`
            // messages in one retail session where our server sent 2). Push the per-doll condition counters so the
            // dorm pose list and the Neural Helix have state to evaluate instead of defaulting to locked.
            SC_PlayerCounterSync conditionCounters = new();
            DollConditionCounters.Append(conditionCounters,
                inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid), tableService);
            connection.Send(conditionCounters);

            // Diagnostic: replay a captured retail login stream verbatim, so we can ask a question no amount of
            // guessing answers — is the per-doll unlock state that satisfies the dorm poses, Helix nodes and the
            // level-55 pattern slot present ANYWHERE in retail's server->client stream? If the poses unlock after a
            // replay, the state is in the protocol and the next step is a bisect over these 250 packets. If they stay
            // locked with the real server's own bytes on the wire, the gates are client-side and that is a finding,
            // not a hypothesis. Set ELMO_REPLAY_RETAIL to the path of a stream built by scratch/p153/make_replay.py.
            string? replayPath = Environment.GetEnvironmentVariable("ELMO_REPLAY_RETAIL");

            if (!string.IsNullOrEmpty(replayPath) && File.Exists(replayPath))
            {
                byte[] rawMainMessages = File.ReadAllBytes(replayPath);
                Log.Information("ELMO_REPLAY_RETAIL: replaying {Bytes} bytes from {Path}", rawMainMessages.Length, replayPath);
                connection.SendRawMainMessageHexStream(rawMainMessages, logSummary: false);
            }

            // Retail emits this list ~22 times a session rather than once, and a list that arrives before the
            // client's mod subsystem is ready is discarded. Pushing the LIST again at the very end of the bundle is
            // the cheap insurance (P333). Never enrol here either — see `PushAttachmentStash` (P362).
            PushAttachmentStash(connection);
        }

        /// <summary>
        /// Pushes the account's attachment list so the Weapon Attachments screen and the Lock Plan dialog have state
        /// without being asked for it. **The list only — never `SC_NewGunWeaponMod` (11062).**
        /// </summary>
        /// <remarks>
        /// <para>
        /// **P362 — enrolment at login was the Lock Plan catalogue defect.** This method used to send one
        /// `SC_NewGunWeaponMod` (11062) per owned attachment before the list, on the P333 reading that an attachment
        /// is only a collection member once it has been announced. That is true for a *grant*, but retail's login does
        /// not do it: `steam9` and `steam6` each carry **22 × `SC_GunWeaponMods` (11061) and zero 11062**. The client
        /// builds the Lock Plan card list from what it was *enrolled* with — so with attachments on the account this
        /// login filtered the catalogue down to the powers it had just announced (2 cards for a Burn bag), and with an
        /// empty bag nothing was enrolled and it fell back to the full 17-card catalogue. That is precisely the
        /// reported symptom: *"no attachments, every card is there; the moment we get attachments it breaks."*
        /// Dropping the enrolment fixed it in game (operator-confirmed, 2026-10-31), with the store still rendering the
        /// account's attachments.
        /// </para>
        /// <para>
        /// **Why dropping it does not regress the store.** P333's own measurement already said so: replaying *retail's*
        /// 1,097-entry list through this channel produced `Own 1097/1800` with no `11062` at all. The earlier
        /// "Own 0/1800 with rows in `WeaponMods`" session was a list the client discarded because it arrived before its
        /// mod subsystem was ready — which is why the list is pushed **twice**, at the top and the end of the login
        /// bundle, as retail does (22 emissions a session, not one).
        /// </para>
        /// <para>
        /// A real acquisition still enrols itself: `TargetStudyDropBuilder` sends one `SC_NewGunWeaponMod` per kept
        /// attachment at the stage result, which is the only place it belongs.
        /// </para>
        /// </remarks>
        private void PushAttachmentStash(Connection connection)
        {
            if (connection.Account is null) return;

            SC_GunWeaponMods list = GunWeaponHandler.BuildWeaponMods(inventoryService, connection.Account.Uid);
            Log.Information("Login: pushing GunWeaponMods, {Count} attachment(s) [{Ids}]",
                list.Mods.Count, string.Join(",", list.Mods.Select(mod => mod.StcId)));
            connection.SendAutoEncrypted(list);
        }
    }
}