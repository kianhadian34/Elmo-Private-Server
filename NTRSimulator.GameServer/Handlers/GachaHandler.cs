using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Table;
using NTRSimulator.Database.Core;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Extensions;
using NTRSimulator.GameServer.Services;
using Serilog;
using System;
using System.Linq;

namespace NTRSimulator.GameServer.Handlers
{
    public sealed class GachaHandler(
        IGunService gunService,
        IItemService itemService,
        IInventoryService inventoryService,
        ITableService tableService,
        NTRSimulatorDbContext db) : GachaHandlerBase
    {
        public override void HandleGetGachaCumulativeInfo(CS_GetGachaCumulativeInfo request, Connection connection)
        {
            // This map is what tells the client which banners exist and how far along each one is.
            // Answering with an empty map made a banner disappear from the list after a draw, even
            // though the draw itself succeeded — the client had no cumulative entry for it any more.
            SC_GetGachaCumulativeInfo resp = new SC_GetGachaCumulativeInfo();

            uint uid = connection.Account?.Uid ?? 0;
            List<GachaProgressEntity> rows = uid == 0
                ? []
                : db.GachaProgress.Where(p => EF.Property<uint>(p, "AccountUid") == uid).ToList();

            // Banners we have drawn on, plus the two ids observed from this client, so a banner is
            // never hidden merely because it has no progress row yet.
            uint[] knownBanners = [4101, 168001];

            foreach (uint bannerId in knownBanners.Union(rows.Select(r => r.GachaId)))
            {
                GachaProgressEntity? row = rows.FirstOrDefault(r => r.GachaId == bannerId);
                resp.EMFOHMKKMKA[bannerId] = new KBDFEEOPPJK
                {
                    GachaTimes = (uint)(row?.Step ?? 0),
                };
            }

            connection.SendAutoEncrypted<IMessage>(resp);
            Log.Information("Gacha: cumulative info for {Count} banner(s)", resp.EMFOHMKKMKA.Count);
        }

        // Retail pools, resolved from this build's own tables (GunData.EnName + rank).
        private static readonly uint[] EliteDolls = { 1060, 1015, 1021, 1025, 1027, 1029, 1033, 1043 };
        private static readonly uint[] StandardDolls = { 1017, 1009, 1022, 1026, 1008, 1036, 1038, 1024 };
        private const uint FeaturedDoll = 1060;

        private const double EliteRate = 0.0189;
        private const double StandardDollRate = 0.065;
        private const double StandardWeaponRate = 0.065;
        private const int SoftPityStart = 58;
        private const int HardPity = 80;

        public override void HandleGachaOnetime(CS_GachaOnetime request, Connection connection)
        {
            SC_GachaAcquirement resp = new SC_GachaAcquirement { GachaId = request.GachaId };
            DrawStandardBanner(connection, request.GachaId, 1, resp);
            connection.SendAutoEncrypted<IMessage>(resp);
        }

        private void DrawStandardBanner(Connection connection, uint gachaId, int count, SC_GachaAcquirement resp)
        {
            if (connection.Account is not { } account)
            {
                Log.Warning("Gacha: draw without an account on the connection");
                return;
            }

            // The reply object arrives pre-populated with the old canned drops; clearing is what
            // keeps a ten-pull at ten entries. Without it the client received 20 for a 10-pull and
            // discarded the response.
            resp.Drops.Clear();

            List<GunWeaponData> weapons = tableService.GetTable<GunWeaponData>();
            List<uint> standardWeapons = weapons.Where(w => WeaponTier(w) == 4).Select(w => w.Id).ToList();
            List<uint> retiredWeapons = weapons.Where(w => WeaponTier(w) == 3).Select(w => w.Id).ToList();
            List<GunData> allDolls = tableService.GetTable<GunData>();
            HashSet<uint> owned = inventoryService.GetPlayerInventory<GunEntity>(account.Uid)
                .Select(g => g.GunId).ToHashSet();

            uint uid = account.Uid;
            GachaProgressEntity? progress = db.GachaProgress
                .FirstOrDefault(p => EF.Property<uint>(p, "AccountUid") == uid && p.GachaId == gachaId);
            if (progress is null)
            {
                progress = new GachaProgressEntity { GachaId = gachaId };
                db.GachaProgress.Add(progress);
                db.Entry(progress).Property("AccountUid").CurrentValue = uid;
            }

            // Aggregate weapon grants before writing: a ten-pull frequently names the same weapon
            // twice, and a per-drop lookup cannot see an insert that has not been saved yet, so the
            // second write violated IX_Items_AccountUid_ItemId and aborted the whole save.
            Dictionary<uint, int> pendingWeapons = new();

            for (int i = 0; i < count; i++)
            {
                bool isFloor = (progress.Step + 1) % 10 == 0;
                uint itemId = RollOne(progress, standardWeapons, retiredWeapons, isFloor, out int tier);

                resp.Drops.Add(new UserDropCache
                {
                    ItemId = itemId,
                    ItemNum = 1,
                    Relate = 0,
                    CIPFHAHNMBM = FMMNODBGEJC.Gacha,
                });

                if (tier == 0)
                {
                    progress.Step = 0;
                    GrantDoll(uid, itemId, allDolls, owned);
                    Log.Information("Gacha: Elite {Doll}", itemId);
                }
                else if (tier == 1)
                {
                    progress.Step++;
                    GrantDoll(uid, itemId, allDolls, owned);
                }
                else
                {
                    progress.Step++;
                    pendingWeapons[itemId] = pendingWeapons.TryGetValue(itemId, out int c) ? c + 1 : 1;
                }
            }

            if (progress.Step >= HardPity) progress.Step = 0;

            foreach (KeyValuePair<uint, int> grant in pendingWeapons)
            {
                ItemEntity? existing = db.Items
                    .FirstOrDefault(it => EF.Property<uint>(it, "AccountUid") == uid && it.ItemId == grant.Key);
                if (existing is not null) existing.Count += grant.Value;
                else
                {
                    ItemEntity created = new ItemEntity { ItemId = grant.Key, Count = grant.Value, Type = 3 };
                    db.Items.Add(created);
                    db.Entry(created).Property("AccountUid").CurrentValue = uid;
                }
            }

            db.SaveChanges();

            resp.GachaTimes = (uint)resp.Drops.Count;

            // Banner-state fields are OFF by default. These are guesses about the counter contract,
            // and after they were introduced the banner disappeared from the client's list following
            // a draw. The draw itself works without them, so they are opt-in via
            // NTR_GACHA_COUNTERS=1 until the real contract is known.
            if (Environment.GetEnvironmentVariable("NTR_GACHA_COUNTERS") == "1")
            {
                resp.Gacha = new GachaRecord { Limit = HardPity, SsrCount = (uint)progress.Step };
                resp.GachaDetails = new GachaDetails
                {
                    GroupCounter = { { gachaId, (uint)(HardPity - progress.Step) } },
                    Limit = { { gachaId, (uint)HardPity } },
                };
            }

            // Tell the client about the dolls it just acquired. Without a roster update the grant is
            // real in the database but invisible in game until a relogin: the draw reply alone does
            // not add anything to the collection, so the refitting room and roster stay stale.
            SC_Guns roster = new SC_Guns();
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(uid))
                roster.Guns.Add(gun.ToProtoGunCharacter());

            SC_GunWeapons weaponsMsg = new SC_GunWeapons();
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
            {
                weaponsMsg.Weapons.Add(weapon.ToProtoWeapon());
                if (weapon.GunId != 0) weaponsMsg.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
            }

            connection.SendAutoEncrypted<IMessage>(roster, weaponsMsg);

            Log.Information("Gacha: banner {Banner} drew {Count}; pity {Step}; roster now {Roster}",
                gachaId, resp.Drops.Count, progress.Step, roster.Guns.Count);
        }

        private void GrantDoll(uint uid, uint itemId, List<GunData> allDolls, HashSet<uint> owned)
        {
            if (owned.Contains(itemId)) return;
            GunData? doll = allDolls.FirstOrDefault(d => d.Id == itemId);
            if (doll is null) return;

            GunEntity gun = GunService.CreateDefault(doll, level: 1);

            // Resolve the costume from CostumeData rather than trusting the derived value: the
            // 11<dollid>00 formula is off by one for some dolls (Nagant 1026 -> 1102601, not
            // 1102600) and those dolls never appear in the refitting room. CostumeData.ModelConfigId
            // carries the doll id. Never fall back to 0 -- a zero costume broke the room outright --
            // so when there is no row, keep the derived value.
            CostumeData? costume = tableService.GetTable<CostumeData>()
                .Where(c => c.ModelConfigId == itemId)
                .OrderBy(c => c.Sequence)
                .FirstOrDefault();

            if (costume is not null)
            {
                gun.CostumeId = costume.Id;
            }
            else
            {
                Log.Information("Gacha: doll {GunId} has no CostumeData row; keeping costume {CostumeId}",
                    itemId, gun.CostumeId);
            }

            gunService.AddGun(uid, gun);
            owned.Add(itemId);

            // Owning a doll does not imply owning its outfit. Costumes are separate rows, and with
            // none present the client renders the doll's default outfit as LOCKED and, for dolls it
            // cannot resolve an outfit for, drops them from the refitting room entirely.
            if (costume is not null)
            {
                bool hasCostume = inventoryService.GetPlayerInventory<CostumeEntity>(uid)
                    .Any(c => c.CostumeId == costume.Id);
                if (!hasCostume)
                {
                    inventoryService.Add(uid, new CostumeEntity { CostumeId = costume.Id });
                    Log.Information("Gacha: granted costume {CostumeId} for doll {GunId}", costume.Id, itemId);
                }
            }
        }

        private static int WeaponTier(GunWeaponData weapon)
        {
            string code = weapon.ResCode ?? string.Empty;
            if (code.EndsWith("_5")) return 5;
            if (code.EndsWith("_4")) return 4;
            if (code.EndsWith("_3")) return 3;
            return 0;
        }

        private static uint RollOne(GachaProgressEntity progress, List<uint> standardWeapons, List<uint> retiredWeapons, bool isFloor, out int tier)
        {
            int sinceElite = progress.Step;
            double elite = EliteRate;
            if (sinceElite >= HardPity - 1) elite = 1.0;
            else if (sinceElite >= SoftPityStart)
                elite = EliteRate + (1.0 - EliteRate) * (sinceElite - (SoftPityStart - 1)) / (double)(HardPity - SoftPityStart + 1);

            double roll = Random.Shared.NextDouble();

            if (roll < elite)
            {
                tier = 0;
                return Random.Shared.Next(2) == 0 ? FeaturedDoll : EliteDolls[Random.Shared.Next(EliteDolls.Length)];
            }

            if (roll < elite + StandardDollRate || (isFloor && roll < elite + StandardDollRate + StandardWeaponRate))
            {
                tier = 1;
                return StandardDolls[Random.Shared.Next(StandardDolls.Length)];
            }

            if (roll < elite + StandardDollRate + StandardWeaponRate || isFloor)
            {
                tier = 2;
                return standardWeapons.Count > 0
                    ? standardWeapons[Random.Shared.Next(standardWeapons.Count)]
                    : retiredWeapons[Random.Shared.Next(Math.Max(1, retiredWeapons.Count))];
            }

            tier = 3;
            if (retiredWeapons.Count > 0) return retiredWeapons[Random.Shared.Next(retiredWeapons.Count)];
            if (standardWeapons.Count > 0) return standardWeapons[Random.Shared.Next(standardWeapons.Count)];
            return StandardDolls[0];
        }

        public override void HandleGachaTentimes(CS_GachaTentimes request, Connection connection)
        {
            uint nowUnix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // MsgScRecordStatisticUpdate
            SC_RecordStatisticUpdate scRecordStatisticUpdate = new()
            {
                CHEOLEADCCB = 1,
                MDAIIFCGJMO = 1
            };
            connection.Send(scRecordStatisticUpdate);
            
            SC_GachaAcquirement gachaAqu = new SC_GachaAcquirement()
            {
                // Echo the pool the client actually drew from. This was hardcoded to 234001, so a
                // draw on 4101 ("Exclusive Procurement" in the standalone client) came back labelled
                // with a pool the client had not asked for and the result screen never opened.
                // Confirmed by byte offset: CS_GachaTentimes carries gachaId in field 1 (4101 observed).
                GachaId = request.GachaId != 0 ? request.GachaId : 234001,
                // The client's UI handler for this message dereferences this record and faults with
                // NullReferenceException when it is null (observed at MJHHAEBLDOG.LFAJKLIMIMO, called
                // from the SC_GachaAcquirement handler). Sent as null, the draw completed, the pity
                // counter advanced, and no result screen ever appeared.
                Gacha = new GachaRecord
                {
                    SsrUp = false,
                    SsrTime = 0,
                    SrUp = false,
                    SrTime = 0,
                    SsrCount = 0,
                    Limit = 50,
                },
                GachaDetails = new GachaDetails
                {
                    GroupCounter = { { request.GachaId != 0 ? request.GachaId : 234001, 50 } },
                    Limit = { { request.GachaId != 0 ? request.GachaId : 234001, 50 } },
                },
                Drops =
                {
                    new UserDropCache()
                    {
                        ItemId = 11030,
                        ItemNum = 1,
                        Relate = 16,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 1082,
                        ItemNum = 1,
                        Relate = 0,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = FMMNODBGEJC.Gacha,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11048,
                        ItemNum = 1,
                        Relate = 18,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11042,
                        ItemNum = 1,
                        Relate = 19,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 10631,
                        ItemNum = 1,
                        Relate = 20,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11010,
                        ItemNum = 1,
                        Relate = 21,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11009,
                        ItemNum = 1,
                        Relate = 22,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11039,
                        ItemNum = 1,
                        Relate = 23,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11022,
                        ItemNum = 1,
                        Relate = 24,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                    new UserDropCache()
                    {
                        ItemId = 11008,
                        ItemNum = 1,
                        Relate = 25,
                        OverflowNum = 0,
                        ExtItems = { },
                        TranItems = { },
                        DropUp = false,
                        CIPFHAHNMBM = 0,
                        WeaponModDisplay = null,
                        
                    },
                },
                GachaTimes = 10,
                Guarantee =
                {
                    { 110001, 60 },
                    { 155001, 70 },
                    { 50001, 70 },
                    { 8001, 70 },
                    { 81001, 60 },
                    { 191001, 60 },
                    { 203001, 60 },
                    { 91001, 70 },
                    { 60001, 70 },
                    { 133001, 70 },
                    { 6001, 60 },
                    { 199001, 60 },
                    { 229001, 70 },
                    { 233001, 70 },
                    { 100001, 60 },
                    { 35001, 60 },
                    { 234001, 60 },
                    { 10001, 70 },
                    { 123001, 70 },
                    { 166001, 80 },
                    { 75001, 60 },
                    { 17001, 60 },
                    { 167001, 70 },
                    { 139001, 70 },
                    { 67001, 60 },
                    { 128001, 60 },
                    { 1101, 79 },
                    { 149001, 70 },
                    { 193001, 60 },
                    { 43001, 60 },
                    { 32001, 70 },
                    { 225001, 70 },
                    { 11001, 60 },
                    { 71001, 60 },
                    { 37001, 60 },
                    { 157001, 70 },
                    { 145001, 70 },
                    { 101001, 70 },
                    { 208001, 70 },
                    { 188001, 100 },
                    { 56001, 70 },
                    { 116001, 60 },
                    { 170001, 60 },
                    { 227001, 70 },
                    { 179001, 70 },
                    { 177001, 70 },
                    { 213001, 60 },
                    { 13001, 60 },
                    { 211001, 60 },
                    { 195001, 60 },
                    { 46001, 70 },
                    { 85001, 60 },
                    { 194001, 70 },
                    { 148001, 60 },
                    { 117001, 70 },
                    { 115001, 70 },
                    { 26001, 70 },
                    { 239001, 70 },
                    { 22001, 70 },
                    { 23001, 60 },
                    { 65001, 60 },
                    { 80001, 70 },
                    { 127001, 70 },
                    { 159001, 70 },
                    { 189001, 60 },
                    { 132001, 60 },
                    { 142001, 60 },
                    { 38001, 70 },
                    { 190001, 70 },
                    { 83001, 60 },
                    { 172001, 60 },
                    { 39001, 60 },
                    { 217001, 60 },
                    { 138001, 60 },
                    { 222001, 60 },
                    { 106001, 60 },
                    { 49001, 60 },
                    { 72001, 70 },
                    { 156001, 60 },
                    { 129001, 70 },
                    { 45001, 60 },
                    { 105001, 70 },
                    { 212001, 70 },
                    { 52001, 70 },
                    { 70001, 70 },
                    { 77001, 60 },
                    { 165001, 70 },
                    { 214001, 70 },
                    { 14001, 70 },
                    { 122001, 60 },
                    { 63001, 60 },
                    { 21001, 60 },
                    { 135001, 70 },
                    { 119001, 70 },
                    { 15001, 60 },
                    { 90021, 80 },
                    { 68001, 70 },
                    { 55001, 60 },
                    { 221001, 100 },
                    { 228001, 60 },
                    { 224001, 60 },
                    { 91011, 70 },
                    { 12001, 70 },
                    { 187001, 70 },
                    { 111001, 70 },
                    { 182001, 60 },
                    { 42001, 70 },
                    { 210001, 70 },
                    { 54001, 70 },
                    { 175001, 70 },
                    { 118001, 60 },
                    { 44001, 70 },
                    { 5001, 70 },
                    { 84001, 70 },
                    { 113001, 70 },
                    { 207001, 60 },
                    { 62001, 70 },
                    { 126001, 60 },
                    { 69001, 60 },
                    { 18001, 70 },
                    { 121001, 70 },
                    { 104001, 60 },
                    { 87001, 60 },
                    { 163001, 70 },
                    { 31001, 60 },
                    { 197001, 60 },
                    { 174001, 60 },
                    { 215001, 60 },
                    { 53001, 60 },
                    { 25001, 60 },
                    { 168001, 60 },
                    { 216001, 70 },
                    { 82001, 70 },
                    { 20001, 70 },
                    { 238001, 60 },
                    { 112001, 60 },
                    { 48001, 70 },
                    { 141001, 70 },
                    { 230001, 60 },
                    { 232001, 60 },
                    { 57001, 60 },
                    { 236001, 60 },
                    { 186001, 80 },
                    { 107001, 70 },
                    { 64001, 70 },
                    { 173001, 70 },
                    { 218001, 70 },
                    { 41001, 60 },
                    { 91021, 70 },
                    { 74001, 70 },
                    { 235001, 70 },
                    { 59001, 60 },
                    { 151001, 70 },
                    { 164001, 60 },
                    { 1001, 79 },
                    { 90001, 80 },
                    { 66001, 70 },
                    { 103001, 70 },
                    { 160001, 60 },
                    { 220001, 70 },
                    { 192001, 70 },
                    { 102001, 60 },
                    { 134001, 60 },
                    { 137001, 70 },
                    { 33001, 60 },
                    { 29001, 60 },
                    { 144001, 60 },
                    { 114001, 60 },
                    { 209001, 60 },
                    { 161001, 70 },
                    { 40001, 70 },
                    { 4001, 50 },
                    { 202001, 70 },
                    { 47001, 60 },
                    { 180001, 60 },
                    { 205001, 60 },
                    { 36001, 70 },
                    { 108001, 60 },
                    { 9001, 60 },
                    { 152001, 60 },
                    { 3001, 60 },
                    { 154001, 60 },
                    { 109001, 70 },
                    { 61001, 60 },
                    { 136001, 60 },
                    { 226001, 60 },
                    { 125001, 70 },
                    { 171001, 70 },
                    { 237001, 70 },
                    { 201001, 60 },
                    { 143001, 70 },
                    { 147001, 70 },
                    { 158001, 60 },
                    { 181001, 70 },
                    { 131001, 70 },
                    { 51001, 60 },
                    { 198001, 70 },
                    { 91031, 70 },
                    { 206001, 70 },
                    { 78001, 70 },
                    { 30001, 70 },
                    { 34001, 70 },
                    { 76001, 70 },
                    { 124001, 60 },
                    { 79001, 60 },
                    { 86001, 70 },
                    { 28001, 70 },
                    { 58001, 70 },
                    { 27001, 60 },
                    { 183001, 70 },
                    { 2001, 70 },
                    { 16001, 70 },
                    { 146001, 60 },
                    { 7001, 60 },
                    { 219001, 80 },
                    { 223001, 70 },
                    { 120001, 60 },
                    { 184001, 60 },
                    { 185001, 70 },
                    { 204001, 70 },
                    { 88001, 70 },
                    { 90031, 80 },
                    { 98001, 100 },
                    { 196001, 70 },
                    { 4101, 50 },
                    { 162001, 60 },
                    { 178001, 60 },
                    { 140001, 60 },
                    { 90011, 80 },
                    { 153001, 70 },
                    { 231001, 70 },
                    { 130001, 60 },
                    { 150001, 80 },
                    { 176001, 60 },
                    { 73001, 60 },
                    { 19001, 60 },
                    { 200001, 70 },
                    { 24001, 70 },
                    { 169001, 70 },
                },
                OBJIBOMKEKD = 1,
                LNMCMKNNILF = false,
                CCEDHLMCBID = null,
            };

            SC_GachaAcquirement gachaAquSkin = new SC_GachaAcquirement()
            {
                GachaId = 221001,
                Gacha = null,
                Drops =
                {

                },
                GachaTimes = 10,
                Guarantee =
                {
                    { 1001, 80 },
                    { 1101, 80 },
                    { 2001, 66 },
                    { 3001, 73 },
                    { 4001, 49 },
                    { 4101, 50 },
                    { 5001, 66 },
                    { 6001, 73 },
                    { 7001, 73 },
                    { 8001, 66 },
                    { 9001, 73 },
                    { 10001, 66 },
                    { 11001, 73 },
                    { 12001, 66 },
                    { 13001, 73 },
                    { 14001, 66 },
                    { 15001, 73 },
                    { 16001, 66 },
                    { 17001, 73 },
                    { 18001, 66 },
                    { 19001, 73 },
                    { 20001, 66 },
                    { 21001, 73 },
                    { 22001, 66 },
                    { 23001, 73 },
                    { 24001, 66 },
                    { 25001, 73 },
                    { 26001, 66 },
                    { 27001, 73 },
                    { 28001, 66 },
                    { 29001, 73 },
                    { 30001, 66 },
                    { 31001, 73 },
                    { 32001, 66 },
                    { 33001, 73 },
                    { 34001, 66 },
                    { 35001, 73 },
                    { 36001, 66 },
                    { 37001, 73 },
                    { 38001, 66 },
                    { 39001, 73 },
                    { 40001, 66 },
                    { 41001, 73 },
                    { 42001, 66 },
                    { 43001, 73 },
                    { 44001, 66 },
                    { 45001, 73 },
                    { 46001, 66 },
                    { 47001, 73 },
                    { 48001, 66 },
                    { 49001, 73 },
                    { 50001, 66 },
                    { 51001, 73 },
                    { 52001, 66 },
                    { 53001, 73 },
                    { 54001, 66 },
                    { 55001, 73 },
                    { 56001, 66 },
                    { 57001, 73 },
                    { 58001, 66 },
                    { 59001, 73 },
                    { 60001, 66 },
                    { 61001, 73 },
                    { 62001, 66 },
                    { 63001, 73 },
                    { 64001, 66 },
                    { 65001, 73 },
                    { 66001, 66 },
                    { 67001, 73 },
                    { 68001, 66 },
                    { 69001, 73 },
                    { 70001, 66 },
                    { 71001, 73 },
                    { 72001, 66 },
                    { 73001, 73 },
                    { 74001, 66 },
                    { 75001, 73 },
                    { 76001, 66 },
                    { 77001, 73 },
                    { 78001, 66 },
                    { 79001, 73 },
                    { 80001, 66 },
                    { 81001, 73 },
                    { 82001, 66 },
                    { 83001, 73 },
                    { 84001, 66 },
                    { 85001, 73 },
                    { 86001, 66 },
                    { 87001, 73 },
                    { 88001, 66 },
                    { 90001, 80 },
                    { 90011, 80 },
                    { 90021, 80 },
                    { 90031, 80 },
                    { 91001, 70 },
                    { 91011, 70 },
                    { 91021, 70 },
                    { 91031, 70 },
                    { 98001, 99 },
                    { 100001, 73 },
                    { 101001, 66 },
                    { 102001, 73 },
                    { 103001, 66 },
                    { 104001, 73 },
                    { 105001, 66 },
                    { 106001, 73 },
                    { 107001, 66 },
                    { 108001, 73 },
                    { 109001, 66 },
                    { 110001, 73 },
                    { 111001, 66 },
                    { 112001, 73 },
                    { 113001, 66 },
                    { 114001, 73 },
                    { 115001, 66 },
                    { 116001, 73 },
                    { 117001, 66 },
                    { 118001, 73 },
                    { 119001, 66 },
                    { 120001, 73 },
                    { 121001, 66 },
                    { 122001, 73 },
                    { 123001, 66 },
                    { 124001, 73 },
                    { 125001, 66 },
                    { 126001, 73 },
                    { 127001, 66 },
                    { 128001, 73 },
                    { 129001, 66 },
                    { 130001, 73 },
                    { 131001, 66 },
                    { 132001, 73 },
                    { 133001, 66 },
                    { 134001, 73 },
                    { 135001, 66 },
                    { 136001, 73 },
                    { 137001, 66 },
                    { 138001, 73 },
                    { 139001, 66 },
                    { 140001, 73 },
                    { 141001, 66 },
                    { 142001, 73 },
                    { 143001, 66 },
                    { 144001, 73 },
                    { 145001, 66 },
                    { 146001, 73 },
                    { 147001, 66 },
                    { 148001, 73 },
                    { 149001, 66 },
                    { 150001, 76 },
                    { 151001, 70 },
                    { 152001, 73 },
                    { 153001, 66 },
                    { 154001, 73 },
                    { 155001, 66 },
                    { 156001, 73 },
                    { 157001, 66 },
                    { 158001, 73 },
                    { 159001, 66 },
                    { 160001, 73 },
                    { 161001, 66 },
                    { 162001, 73 },
                    { 163001, 66 },
                    { 164001, 73 },
                    { 165001, 66 },
                    { 166001, 80 },
                    { 167001, 62 },
                    { 168001, 73 },
                    { 169001, 66 },
                    { 170001, 73 },
                    { 171001, 66 },
                    { 172001, 73 },
                    { 173001, 66 },
                    { 174001, 73 },
                    { 175001, 66 },
                    { 176001, 73 },
                    { 177001, 66 },
                    { 178001, 73 },
                    { 179001, 66 },
                    { 180001, 73 },
                    { 181001, 66 },
                    { 182001, 73 },
                    { 183001, 66 },
                    { 184001, 73 },
                    { 185001, 66 },
                    { 186001, 80 },
                    { 187001, 66 },
                    { 188001, 100 },
                    { 189001, 73 },
                    { 190001, 66 },
                    { 191001, 73 },
                    { 192001, 66 },
                    { 193001, 73 },
                    { 194001, 66 },
                    { 195001, 73 },
                    { 196001, 66 },
                    { 197001, 73 },
                    { 198001, 66 },
                    { 199001, 73 },
                    { 200001, 66 },
                    { 201001, 73 },
                    { 202001, 66 },
                    { 203001, 73 },
                    { 204001, 66 },
                    { 205001, 73 },
                    { 206001, 66 },
                    { 207001, 73 },
                    { 208001, 66 },
                    { 209001, 73 },
                    { 210001, 66 },
                    { 211001, 73 },
                    { 212001, 66 },
                    { 213001, 73 },
                    { 214001, 66 },
                    { 215001, 73 },
                    { 216001, 66 },
                    { 217001, 73 },
                    { 218001, 66 },
                    { 219001, 80 },
                    { 220001, 70 },
                    { 221001, 90 },
                    { 222001, 73 },
                    { 223001, 66 },
                    { 224001, 73 },
                    { 225001, 66 },
                    { 226001, 73 },
                    { 227001, 66 },
                    { 228001, 73 },
                    { 229001, 66 },
                    { 230001, 73 },
                    { 231001, 66 },
                    { 232001, 73 },
                    { 233001, 66 },
                    { 234001, 73 },
                    { 235001, 66 },
                    { 236001, 73 },
                    { 237001, 66 },
                    { 238001, 73 },
                    { 239001, 66 },
                },
                OBJIBOMKEKD = 722,
                LNMCMKNNILF = false,
                CCEDHLMCBID = null,
            };

            SC_PlayerStatusCounterSync playerStatusCounterSync = new()
            {
                Num = 11,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 48027 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000007 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000013 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000014 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000019 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000003 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000006 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000016 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000018 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 1023 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000017 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000021 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000009 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000026 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000027 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000028 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000008 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000024 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000025 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000004 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000005 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000012 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000020 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000001 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000002 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000011 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000022 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000023 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000010 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 3000015 },
                    new PELLFAAPKOL() { SystemId = 30, UniqueId = 22010 },
                },
            };
            SC_AddIndex addIndex = new SC_AddIndex()
            {
                Type = 60,
                Id = 3114663,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync2 = new SC_PlayerStatusCounterSync()
            {
                Num = 6,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync3 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60045 },
                },
            };
            SC_NewGunWeapon newWeapon = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 6,
                    StcId = 11036,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex2 = new SC_AddIndex()
            {
                Type = 20,
                Id = 11036,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync6 = new SC_PlayerStatusCounterSync()
            {
                Num = 4,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 48026 },
                    new PELLFAAPKOL() { SystemId = 30, UniqueId = 22009 },
                },
            };
            SC_AddIndex addIndex3 = new SC_AddIndex()
            {
                Type = 60,
                Id = 3111703,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync8 = new SC_PlayerStatusCounterSync()
            {
                Num = 7,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync9 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60049 },
                },
            };
            SC_NewGunWeapon newGunWeapon2 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 7,
                    StcId = 11048,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_GunWeaponBelong gunWeaponBelong = new SC_GunWeaponBelong()
            {
                Id = 7,
                GunId = 1082,
            };
            SC_AddIndex addIndex4 = new SC_AddIndex()
            {
                Type = 20,
                Id = 11048,
                Ts = 0,
            };
            SC_NewGun newGun = new SC_NewGun()
            {
                Gun = new Gun()
                {
                    Id = 1082,
                    Timestamp = nowUnix,
                    Level = 1,
                    Exp = 120,
                    AuthLevel = 0,
                    Costume = 1108200,
                    CostumeParts = 0,
                    GunClass = 1,
                    
                    PrivateTalentSkillItems = { 0, 0, 0 },
                    PublicTalentSkillItems = { 0, 0, 0 },
                    PublicTalentSkillItemsUid = { 0, 0, 0 },
                    TalentTree = { },
                    IsGetPublicTalentSkillItem = false,
                    Preset = 0,
                    GunTalentConsume = { },
                    TalentResetNum = 0,
                    Details = null,
                    IsAllTalnetUnlock = false,
                    Love = new LoungeChatMessage()
                    {
                        KFIAKLNJHMB = 1,
                        ABOJJOJODME = 0,
                        FDKIHAPHHPD = 0,
                        APPPIAJDHLD = false,
                        PCPEAMOJPCF = 0,
                    },
                    DKKBDFJPOOA = { },
                    NJKHKDCNJPK = { 0 },
                    PresetId = 0,
                    GrassGroup = { },
                    MHBBHAHAIGD = 0,
                    BattleAiPreset = null,
                    NGJCBNLMPHP = 0,
                    INKGHGACOKA = { 0 },
                    HMKBFECHGJD = { 0 },
                    HEENBCJCHFG = 0,
                    WeaponId = 7,
                },
            };
            SC_AddIndex addIndex5 = new SC_AddIndex()
            {
                Type = 10,
                Id = 1082,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync15 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1351 },
                },
            };
            SC_AddIndex addIndex6 = new SC_AddIndex()
            {
                Type = 13,
                Id = 1108200,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync17 = new SC_PlayerStatusCounterSync()
            {
                Num = 5,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 48026 },
                    new PELLFAAPKOL() { SystemId = 30, UniqueId = 22009 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync18 = new SC_PlayerStatusCounterSync()
            {
                Num = 2,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1241 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync19 = new SC_PlayerStatusCounterSync()
            {
                Num = 5,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1341 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync20 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402606 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402607 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402608 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402601 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402602 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402603 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402604 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402605 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync21 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402609 },
                    new PELLFAAPKOL() { SystemId = 1, UniqueId = 402610 },
                    new PELLFAAPKOL() { SystemId = 49, UniqueId = 108211 },
                },
            };
            SC_AddIndex addIndex7 = new SC_AddIndex()
            {
                Type = 60,
                Id = 3116693,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync23 = new SC_PlayerStatusCounterSync()
            {
                Num = 8,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync24 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60048 },
                },
            };
            SC_NewGunWeapon newGunWeapon3 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 8,
                    StcId = 11045,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex8 = new SC_AddIndex()
            {
                Type = 20,
                Id = 11045,
                Ts = 0,
            };
            SC_AddIndex addIndex9 = new SC_AddIndex()
            {
                Type = 60,
                Id = 3116623,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync28 = new SC_PlayerStatusCounterSync()
            {
                Num = 9,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync29 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60041 },
                },
            };
            SC_NewGunWeapon newGunWeapon4 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 9,
                    StcId = 11017,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex10 = new SC_AddIndex()
            {
                Type = 20,
                Id = 11017,
                Ts = 0,
            };
            SC_NewGunWeapon newGunWeapon5 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 10,
                    StcId = 11039,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex11 = new SC_AddIndex()
            {
                Type = 60,
                Id = 3111583,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync34 = new SC_PlayerStatusCounterSync()
            {
                Num = 10,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync35 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60222 },
                },
            };
            SC_NewGunWeapon newGunWeapon6 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 11,
                    StcId = 10631,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex12 = new SC_AddIndex()
            {
                Type = 20,
                Id = 10631,
                Ts = 0,
            };
            SC_AddIndex addIndex13 = new SC_AddIndex()
            {
                Type = 60,
                Id = 3111753,
                Ts = 0,
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync39 = new SC_PlayerStatusCounterSync()
            {
                Num = 11,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 63, UniqueId = 1311 },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync40 = new SC_PlayerStatusCounterSync()
            {
                Num = 1,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60054 },
                },
            };
            SC_NewGunWeapon newGunWeapon7 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 12,
                    StcId = 10361,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_AddIndex addIndex14 = new SC_AddIndex()
            {
                Type = 20,
                Id = 10361,
                Ts = 0,
            };
            SC_NewGunWeapon newGunWeapon8 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 13,
                    StcId = 11009,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_PlayerStatusCounterSync playerStatusCounterSync44 = new SC_PlayerStatusCounterSync()
            {
                Num = 2,
                Watchers =
                {
                    new PELLFAAPKOL() { SystemId = 39, UniqueId = 60054 },
                },
            };
            SC_NewGunWeapon newGunWeapon9 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 14,
                    StcId = 10361,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_NewGunWeapon newGunWeapon10 = new SC_NewGunWeapon()
            {
                Weapon = new GunWeaponLite()
                {
                    Id = 15,
                    StcId = 11010,
                    Level = 1,
                    GunId = 0,
                    BreakTimes = 1,
                    Exp = 0,

                    WeaponMods = { },
                },
            };
            SC_CommonQuestCountUpdate commonQuestCountUpdate = new SC_CommonQuestCountUpdate()
            {
                Counters = new CommonQuestCounters()
                {
                    Type = CommonQuestCounters.Types.Type.Guide,
                    Rewards =
                    {
                        { 3000001, false },
                        { 402601, false },
                        { 40001, false },
                        { 44012, false },
                        { 44015, false },
                        { 46032, false },
                        { 71007, false },
                    },
                    PhaseRewards = { },
                    JGOJBNHMJJH = { },
                },
            };
            SC_ResourceUpdate resourceUpdate = new SC_ResourceUpdate()
            {
                ResourceEx =
                {
                    { 45, 93 },
                    { 16, 18 },
                    { 47, 24 },
                },
            };
            SC_AddIndex addIndex15 = new SC_AddIndex()
            {
                Type = 37,
                Id = 23023,
                Ts = nowUnix,
            };
            SC_OutfitCollectionScoreUpdate outfitCollectionScoreUpdate = new SC_OutfitCollectionScoreUpdate()
            {
                Score = 62,
            };
            SC_AddIndex addIndex16 = new SC_AddIndex()
            {
                Type = 12,
                Id = 21011,
                Ts = 0,
            };
            SC_OutfitCollectionScoreUpdate outfitCollectionScoreUpdate2 = new SC_OutfitCollectionScoreUpdate()
            {
                Score = 64,
            };
            SC_CommonQuestCountUpdate commonQuestCountUpdate2 = new SC_CommonQuestCountUpdate()
            {
                Counters = new CommonQuestCounters()
                {
                    Type = CommonQuestCounters.Types.Type.LoadingPicture,
                    Rewards =
                    {
                        { 1311, false },
                    },
                    PhaseRewards = { },
                    JGOJBNHMJJH =
                    {
                        { 1311, nowUnix },
                    },
                },
            };

            UserDropCache CreateItem(uint itemId, uint amount)
            {
                return new UserDropCache()
                {
                    ItemId = itemId,
                    ItemNum = amount,
                    Relate = 0,
                    OverflowNum = 0,
                    ExtItems = { },
                    TranItems = { },
                    DropUp = false,
                    CIPFHAHNMBM = FMMNODBGEJC.Gacha,
                    WeaponModDisplay = null,
                    
                };
            }

            // normal 
            // 3d dorm skin 221001
            SC_GachaAcquirement gachaAquirementResp = null;

            if (request.GachaId == 221001)
            {
                //GachaClothesData
                // 31083 可露凯ssr, 31086 安朵丝sr, 31096罗蕾莱ssr, 31097, 31095莱娅ssr, 31107
                uint[] skinPool = [31083, 31096, 31095];

                for (int i = 0; i < 10; i++)
                {
                    gachaAquSkin.Drops.Add(CreateItem(skinPool[Random.Shared.Next(skinPool.Length)], 999));
                }

                //gachaAquSkin.Drops.Add(CreateItem(210150101, 1));
                //gachaAquSkin.Drops.Add(CreateItem(210150601, 1));
                //gachaAquSkin.Drops.Add(CreateItem(300021, 1));
                //gachaAquSkin.Drops.Add(CreateItem(210150101, 1));
                //gachaAquSkin.Drops.Add(CreateItem(31019, 1));
                //gachaAquSkin.Drops.Add(CreateItem(506, 1));

                for (int i = 0; i < 20; i++)
                {
                    gachaAquSkin.Drops.Add(CreateItem(1032, 999));
                }

                gachaAquirementResp = gachaAquSkin;
            }

            else
            {
// Standard "Targeted Procurement" banner: real pools, real rates.
                    DrawStandardBanner(connection, request.GachaId, 10, gachaAqu);
                    gachaAquirementResp = gachaAqu;
            }

            // Diagnostic (NTR_GACHA_MINIMAL=1): send only the acquisition, dropping the other
            // ~19 sync messages. Used to bisect which message makes the client log
            // "服务器返回[移除]了一个不存在/未存储的人形". Defaults off.
            if (Environment.GetEnvironmentVariable("NTR_GACHA_MINIMAL") == "1")
            {
                Log.Information("Gacha: minimal reply (acquisition only)");
                connection.SendAutoEncrypted<IMessage>(gachaAquirementResp);
                return;
            }

            //"9B 00 00 61 0C"
            connection.SendAutoEncrypted<IMessage>(
                    playerStatusCounterSync,
                    addIndex,
                    playerStatusCounterSync2,
                    playerStatusCounterSync3,
                    newWeapon,
                    addIndex2,
                    playerStatusCounterSync6,
                    addIndex3,
                    playerStatusCounterSync8,
                    playerStatusCounterSync9,
                    newGunWeapon2,
                    gunWeaponBelong,
                    addIndex4,
                    newGun,
                    addIndex5,
                    playerStatusCounterSync15,
                    addIndex6,
                    playerStatusCounterSync17,
                    playerStatusCounterSync18,
                    playerStatusCounterSync19,
                    playerStatusCounterSync20,
                    playerStatusCounterSync21,
                    addIndex7,
                    playerStatusCounterSync23,
                    playerStatusCounterSync24,
                    newGunWeapon3,
                    addIndex8,
                    addIndex9,
                    playerStatusCounterSync28,
                    playerStatusCounterSync29,
                    newGunWeapon4,
                    addIndex10,
                    newGunWeapon5,
                    addIndex11,
                    playerStatusCounterSync34,
                    playerStatusCounterSync35,
                    newGunWeapon6,
                    addIndex12,
                    addIndex13,
                    playerStatusCounterSync39,
                    playerStatusCounterSync40,
                    newGunWeapon7,
                    addIndex14,
                    newGunWeapon8,
                    playerStatusCounterSync44,
                    newGunWeapon9,
                    newGunWeapon10,

                    gachaAquirementResp,

                    commonQuestCountUpdate,
                    resourceUpdate,
                    addIndex15,
                    outfitCollectionScoreUpdate,
                    addIndex16,
                    outfitCollectionScoreUpdate2,
                    commonQuestCountUpdate2);
        }

    }
}
