using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Common.Utils;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;
using System;
using System.Linq;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class GachaHandler(
        IGunService gunService,
        IItemService itemService,
        IInventoryService inventoryService,
        ITableService tableService,
        ElmoSimulatorDbContext db) : GachaHandlerBase
    {
        /// <summary>
        /// Builds the cumulative banner map the client uses to list banners and render their tracks.
        /// One implementation for both the login fetch and the post-draw push, so the counter and the
        /// reward list can never disagree -- that mismatch is what made banners disappear.
        ///
        /// KBDFEEOPPJK { GachaTimes, Rewards }: GachaTimes is the pull counter, and Rewards is the
        /// reward-row ids of that banner's own track, taken in table order up to the counter.
        /// Track: ActivityGachaGroupData (Group = banner config id -> GachaGroup ids) joined to
        /// ActivityGachaRewardData (GachaGroup -> rows ordered by Id).
        /// </summary>
        private SC_GetGachaCumulativeInfo BuildCumulativeInfo(uint uid)
        {
            SC_GetGachaCumulativeInfo resp = new SC_GetGachaCumulativeInfo();
            uint[] knownBanners = ServedBanners;

            List<GachaProgressEntity> progressRows = uid == 0
                ? []
                : db.GachaProgress.Where(p => EF.Property<uint>(p, "AccountUid") == uid).ToList();

            List<ActivityGachaGroupData> groups = tableService.GetTable<ActivityGachaGroupData>();
            List<ActivityGachaRewardData> rewards = tableService.GetTable<ActivityGachaRewardData>();

            foreach (uint bannerId in knownBanners.Union(progressRows.Select(r => r.GachaId)))
            {
                GachaProgressEntity? row = progressRows.FirstOrDefault(r => r.GachaId == bannerId);
                uint step = (uint)(row?.Step ?? 0);

                KBDFEEOPPJK entry = new KBDFEEOPPJK { GachaTimes = step };

                uint configId = bannerId % 1000;
                HashSet<uint> groupIds = groups
                    .Where(g => g.Group == configId)
                    .Select(g => g.GachaGroup)
                    .ToHashSet();

                if (groupIds.Count > 0)
                {
                    IEnumerable<uint> track = rewards
                        .Where(r => groupIds.Contains(r.GachaGroup))
                        .OrderBy(r => r.Id)
                        .Select(r => r.Id)
                        .Take((int)Math.Min(step, 50u));

                    entry.Rewards.AddRange(track);
                }

                resp.EMFOHMKKMKA[bannerId] = entry;
            }

            return resp;
        }

        public override void HandleGetGachaCumulativeInfo(CS_GetGachaCumulativeInfo request, Connection connection)
        {
            SC_GetGachaCumulativeInfo resp = BuildCumulativeInfo(connection.Account?.Uid ?? 0);

            connection.SendAutoEncrypted<IMessage>(resp);
            Log.Information("Gacha: cumulative info for {Count} banner(s): {Detail}",
                resp.EMFOHMKKMKA.Count,
                string.Join("; ", resp.EMFOHMKKMKA.Select(kv =>
                    $"banner {kv.Key} times {kv.Value.GachaTimes} rewards {kv.Value.Rewards.Count}")));
        }

        // Character pools: the Elite pool is the banner's featured doll plus the standards from that
        // banner's own rate disclosure (GachaRules.StandardElitesFor — seven on the May banners, eight
        // on the October rotation). Sweeping every rarity-5 row in
        // GunData put limited dolls on unrelated banners — Mechty dropped from the Phaetusa banner,
        // because 45 of the 52 rarity-5 rows are limited and no table field distinguishes them.
        //
        // The Standard (SR) and weapon pools stay table-driven: every rarity-4 doll and every tier-4
        // weapon is legitimately available on a character banner.

        /// <summary>Fallback pools, used only when the roster table carries no recognisable ranks.</summary>
        private static readonly uint[] FallbackElite = [1015, 1021, 1025, 1027, 1029, 1033, 1043];
        private static readonly uint[] FallbackStandard = [1017, 1009, 1022, 1026, 1008, 1036, 1038, 1024];

        /// <summary>
        /// Dolls the server must never grant. **Empty by default** — the filter exists as a lever, not a
        /// verdict: P503 suspected Koleda `1079` and then cleared her.
        /// </summary>
        /// <remarks>
        /// What P503 actually measured. With a 10-doll roster that included `1079`, the refitting room's
        /// doll grid threw a `NullReferenceException` inside its item binder on every frame (22 exceptions
        /// on a quiet visit, 660 while the room stayed open; the frame rate fell to 4-5 fps) and
        /// `Combat Start` stayed greyed with her deployed. The starter reset ran, and then **she was
        /// restored — weapon `2148`, core `62`, exactly the state that had been broken — and the room and
        /// combat both rendered normally.** So she was never the trigger; one of the seven other dolls the
        /// reset removed is, and it is still unidentified.
        /// Falsified as causes for her: record shape, the clock/release gate, `CostumeData`, the Helix tree
        /// (`SquadTalentGunData` → tree 1062 exists in full), Master Entries for core 62, the index map,
        /// and `SC_LobbyGetGunSetting` membership.
        /// Set <c>ELMO_BLOCKED_DOLLS=1079,1080</c> to use it deliberately; unset or empty disables it.
        /// </remarks>
        private static readonly HashSet<uint> BlockedDolls = ParseBlockedDolls(
            Environment.GetEnvironmentVariable("ELMO_BLOCKED_DOLLS"));

        /// <summary>
        /// Probe: doll ids whose `SC_NewGun` announcement is skipped, so the room's rail can be tested with and
        /// without it. `ELMO_NO_NEWGUN=1036`. Empty by default — it exists to bisect, not to ship.
        /// </summary>
        private static readonly HashSet<uint> SuppressNewGun = ParseIdList(
            Environment.GetEnvironmentVariable("ELMO_NO_NEWGUN"));

        private static HashSet<uint> ParseIdList(string? raw) => ParseBlockedDolls(raw);

        private static HashSet<uint> ParseBlockedDolls(string? raw)
        {
            HashSet<uint> ids = new();
            if (string.IsNullOrWhiteSpace(raw)) return ids;

            foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (uint.TryParse(part, out uint id) && id != 0) ids.Add(id);
            }

            if (ids.Count > 0)
                Log.Information("Gacha: blocked dolls (never granted) [{Ids}]", string.Join(",", ids));
            return ids;
        }

        /// <summary>Banners this server serves and tracks a counter for.</summary>
        /// <remarks>
        /// Not a rail registry — the client's clock selects the cards (P146). It decides which banners get
        /// a live pity counter in <c>SC_Record.guarantee</c> and in the post-draw reply, and which appear
        /// in <c>SC_GetGachaCumulativeInfo</c>.
        ///
        /// Every banner whose window contains the clock is served, read from the client's own gacha table
        /// (P151). The hardcoded list is the fallback for when that table cannot be read — it is what the
        /// server served before the table was parsed, and pinning <c>ELMO_SERVER_TIME</c> into May still
        /// needs 168001's counter to be right.
        /// </remarks>
        internal static uint[] ServedBanners => Served.Value;

        internal static readonly Lazy<uint[]> Served = new(() =>
        {
            // The client's clock is the one the server hands it (`SC_Sync.timestamp`, from
            // StaticConfig.ServerTimeUnix), so banner liveness has to be judged by that same clock. Judging it by
            // the host clock splits the two as soon as ELMO_SERVER_TIME is pinned anywhere else: a banner the
            // client draws is then not "live" to the server, so it is never named in SC_GachaList and carries no
            // pity counter (P505 — a banner built for Asteria at a 2027 pin was read from the table and then
            // silently dropped). ServerTimeUnix falls back to the real clock when the pin is unset, so this is
            // the same value as before in the default case.
            long now = StaticConfig.ServerTimeUnix;
            uint[] live =
            [
                .. GachaBannerTable.Banners.Values
                    // Permanent banners (End = 0) have no window at all, so IsLive is false for them by
                    // definition — the standard banner 1001 was silently absent from every list we sent. The
                    // 2.7 capture shows the up-selection firing on exactly that banner (P304).
                    .Where(banner => banner.IsModelled && (banner.IsLive(now) || !banner.HasWindow))
                    .Select(banner => banner.Id)
                    .OrderBy(id => id)
            ];

            return live.Length > 0 ? live : [168001, 248001, 201001, 209001, 249001, 202001, 210001];
        });

        /// <summary>Log once whether the client's gacha table is behind the drops this server rolls.</summary>
        private static readonly int TableBanners = LogGachaTable();

        private static int LogGachaTable()
        {
            int count = GachaBannerTable.Banners.Count;
            if (count == 0)
            {
                Log.Warning("Gacha: client gacha table unavailable ({Error}) — falling back to the built-in banner lists",
                    GachaBannerTable.LoadError);
            }
            else
            {
                Log.Information("Gacha: {Count} banners read from {Path}", count, GachaBannerTable.Path);
            }

            return count;
        }

        /// <summary>
        /// Writes the live pity countdown into a reply.
        /// </summary>
        /// <remarks>
        /// The banner's "N access(es) will guarantee obtaining an Elite Item" line is rendered straight
        /// from <c>Guarantee</c>, so a canned value freezes the countdown: the Phaetusa banner showed a
        /// constant 60 while the real counter advanced underneath it (docs Phase 141). Retail sends one
        /// entry per banner carrying the remaining accesses, so the entry has to be recomputed after every
        /// draw — including for the other banners, since the panel renders the whole map.
        /// </remarks>
        private void ApplyPityCounters(SC_GachaAcquirement resp, uint uid, uint gachaId, int pity, int step, bool ssrUp)
        {
            uint remaining = (uint)Math.Max(0, pity - step);

            resp.Guarantee[gachaId] = remaining;
            resp.GachaDetails.GroupCounter[gachaId] = remaining;
            resp.GachaDetails.Limit[gachaId] = (uint)pity;

            if (resp.Gacha is not null)
            {
                resp.Gacha.SsrCount = (uint)step;
                resp.Gacha.Limit = (uint)pity;
                // Tells the client the next Elite on this banner is the rate-up doll.
                resp.Gacha.SsrUp = ssrUp;
            }

            // One query for every other served banner rather than one per banner: with the whole rail
            // served this loop is ~190 entries and it runs on every pull.
            foreach ((uint other, uint otherRemaining) in GachaRules.RemainingFor(db, uid, ServedBanners.Where(b => b != gachaId)))
                resp.Guarantee[other] = otherRemaining;
        }

        /// <summary>One draw's resolved pools, built per call from the loaded tables.</summary>
        private sealed record GachaPools(
            List<uint> Elite,
            List<uint> Standard,
            List<uint> StandardWeapons,
            List<uint> RetiredWeapons,
            uint Featured,
            List<uint> StandardRateUp);

        /// <summary>Archives granted per duplicate copy of a doll.</summary>
        private const uint ArchivesPerDuplicate = 30;

        /// <summary>Neural Fortification cap (V6).</summary>
        public const uint MaxGrade = 6;

        /// <summary>Archive ("core item") for a doll, resolved from the roster rather than a formula.</summary>
        private static uint ArchiveItemId(uint dollId, List<GunData> allDolls) =>
            GachaRules.ArchiveItemId(dollId, allDolls.FirstOrDefault(d => d.Id == dollId)?.CoreItemId ?? 0);

        /// <summary>
        /// Redundant Pieces (item 47 — the same currency the 8th-copy doll conversion uses). A weapon
        /// banner's disclosure grants 12 of them for a Standard weapon and 60 for an Elite.
        /// </summary>
        private const uint RedundantPiecesItemId = 47;

        /// <summary>
        /// `CS_GachaSelectUp` — the player picks the banner's "up" target (P303).
        /// </summary>
        /// <remarks>
        /// The reply echoes the selection, which is what the client uses to confirm the choice; the value is also
        /// persisted on the banner's <see cref="GachaProgressEntity"/> row so it survives a relog. The pick is not
        /// validated against the banner's featured list — see the remarks on `UpDollId`.
        /// </remarks>
        public override void HandleGachaSelectUp(CS_GachaSelectUp request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;
            GachaProgressEntity? progress = db.GachaProgress
                .FirstOrDefault(p => EF.Property<uint>(p, "AccountUid") == uid && p.GachaId == request.GachaId);
            if (progress is null)
            {
                progress = new GachaProgressEntity { GachaId = request.GachaId };
                db.GachaProgress.Add(progress);
                db.Entry(progress).Property("AccountUid").CurrentValue = uid;
            }

            progress.UpDollId = request.OAIDHJMAEMM;
            db.SaveChanges();

            Log.Information("GachaSelectUp: uid {Uid} banner {Banner} up -> {Doll}",
                uid, request.GachaId, request.OAIDHJMAEMM);

            connection.Send(new SC_GachaSelectUp
            {
                GachaId = request.GachaId,
                OAIDHJMAEMM = request.OAIDHJMAEMM,
            });
        }

        // Distribution and pity live in GachaRules so the draw, the counter fields and SC_Record
        // cannot drift apart. Those are the retail *base* per-pull rates; the "overall" figures on
        // the same disclosure screen are what the 10th-access guarantee and the pity ramp produce.
        public override void HandleGachaOnetime(CS_GachaOnetime request, Connection connection)
        {
            uint pity = (uint)GachaRules.PityFor(request.GachaId);

            // Same non-null counter shape as the ten-pull reply: the client's result handler
            // dereferences Gacha, so a single Access with it null faults instead of showing the card.
            SC_GachaAcquirement resp = new SC_GachaAcquirement
            {
                GachaId = request.GachaId,
                Gacha = new GachaRecord { Limit = pity },
                GachaDetails = new GachaDetails { Limit = { { request.GachaId, pity } } },
            };

            // DrawStandardBanner sends the filled drop list itself, before the roster.
            DrawStandardBanner(connection, request.GachaId, 1, resp);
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
            List<GunData> allDolls = tableService.GetTable<GunData>();

            // Weapon banners ("Military Upgrade") are the same engine with a different pool and rate set:
            // no dolls at all, Elite = the nine disclosed 5★ weapons, Standard/Retired = the 4★/3★ weapon
            // lists from the banner's own GachaData row (`f23`).
            GachaRules.WeaponPool? weaponPool = GachaRules.WeaponPoolFor(gachaId);
            GachaBanner? liveBanner = GachaRules.BannerFor(gachaId);
            bool isWeaponBanner = weaponPool is not null;

            HashSet<uint> weaponIds = weapons.Select(w => w.Id).ToHashSet();
            HashSet<uint> dollIds = allDolls.Select(d => d.Id).ToHashSet();

            GachaPools pools;
            if (weaponPool is not null)
            {
                pools = new(
                    // The featured weapon is drawn by PickElite, so it is kept out of the unfeatured
                    // list exactly as the character banners keep their featured doll out of theirs — the
                    // disclosed 75 % is then 75 % and not 75 % + a share of the remaining 25 %.
                    Elite: [.. weaponPool.Elite.Where(id => id != weaponPool.Featured && weaponIds.Contains(id))],
                    Standard: [],
                    StandardWeapons: [.. weaponPool.Standard.Where(weaponIds.Contains)],
                    RetiredWeapons: [.. weaponPool.Retired.Where(weaponIds.Contains)],
                    Featured: weaponPool.Featured,
                    StandardRateUp: [.. weaponPool.StandardRateUp.Where(weaponIds.Contains)]);
            }
            else if (liveBanner is not null)
            {
                // Character and standard banners: every pool comes from that banner's own row. The
                // table lists the 4★ dolls and the 4★/3★ weapons the banner actually discloses, which
                // is narrower than "every rank-4 row in the roster" — the difference the hardcoded path
                // could not express.
                IReadOnlyList<uint> standardDolls = liveBanner.DollStandard.Count > 0
                    ? liveBanner.DollStandard
                    : [.. allDolls.Where(d => d.Rank == 4).Select(d => d.Id).OrderBy(id => id)];
                IReadOnlyList<uint> standardWeapons = liveBanner.WeaponStandard.Count > 0
                    ? liveBanner.WeaponStandard
                    : [.. weapons.Where(w => WeaponTier(w) == 4).Select(w => w.Id).OrderBy(id => id)];
                IReadOnlyList<uint> retiredWeapons = liveBanner.WeaponRetired.Count > 0
                    ? liveBanner.WeaponRetired
                    : [.. weapons.Where(w => WeaponTier(w) == 3).Select(w => w.Id).OrderBy(id => id)];

                pools = new(
                    Elite: [.. liveBanner.DollElite.Where(dollIds.Contains)],
                    Standard: [.. standardDolls.Where(dollIds.Contains)],
                    StandardWeapons: [.. standardWeapons.Where(weaponIds.Contains)],
                    RetiredWeapons: [.. retiredWeapons.Where(weaponIds.Contains)],
                    Featured: liveBanner.Featured,
                    StandardRateUp: []);
            }
            else
            {
                pools = new(
                    Elite: [.. GachaRules.StandardElitesFor(gachaId).Where(id => allDolls.Any(d => d.Id == id))],
                    Standard: [.. allDolls.Where(d => d.Rank == 4).Select(d => d.Id).OrderBy(id => id)],
                    StandardWeapons: [.. weapons.Where(w => WeaponTier(w) == 4).Select(w => w.Id).OrderBy(id => id)],
                    RetiredWeapons: [.. weapons.Where(w => WeaponTier(w) == 3).Select(w => w.Id).OrderBy(id => id)],
                    Featured: GachaRules.FeaturedFor(gachaId),
                    StandardRateUp: []);
            }

            // Dolls this client build cannot carry. Owning one aborts the refitting room's grid bind on
            // every frame (NullReferenceException inside the item binder, ~4-5 fps) and greys out
            // Combat Start when she is deployed — measured on Koleda 1079, P503. Removed from the pools
            // so a live banner that features her can never grant her again; ELMO_BLOCKED_DOLLS overrides.
            HashSet<uint> blocked = BlockedDolls;
            if (blocked.Count > 0)
            {
                int eliteBefore = pools.Elite.Count, standardBefore = pools.Standard.Count;
                pools = pools with
                {
                    Elite = [.. pools.Elite.Where(id => !blocked.Contains(id))],
                    Standard = [.. pools.Standard.Where(id => !blocked.Contains(id))],
                };

                if (eliteBefore != pools.Elite.Count || standardBefore != pools.Standard.Count)
                {
                    Log.Warning("Gacha: banner {GachaId} pools held blocked doll(s) [{Ids}] — elite {EliteBefore}->{EliteAfter}, standard {StandardBefore}->{StandardAfter}",
                        gachaId, string.Join(",", blocked), eliteBefore, pools.Elite.Count, standardBefore, pools.Standard.Count);
                }
            }

            // The roster arrives from a table package, so an unexpected build must still be able to
            // draw: fall back to the eight-name lists only when a rank is entirely absent. A weapon
            // banner has no Standard *dolls* by design, so the doll check does not apply to it.
            if (!isWeaponBanner && (pools.Elite.Count == 0 || pools.Standard.Count == 0))
            {
                Log.Warning("Gacha: GunData has no rank-5/rank-4 rows (elite {Elite}, standard {Standard}); using fallback pools",
                    pools.Elite.Count, pools.Standard.Count);
                pools = pools with
                {
                    Elite = pools.Elite.Count > 0 ? pools.Elite : [.. FallbackElite.Where(id => !blocked.Contains(id))],
                    Standard = pools.Standard.Count > 0 ? pools.Standard : [.. FallbackStandard.Where(id => !blocked.Contains(id))],
                };
            }

            // P552: a configured second rate-up is a promise, not a hint. The table's f22 pool can lose the
            // doll — the 1229935 rebuild dropped 1082 from row 257001 while keeping her in f27 — and
            // SecondUpFor then quietly returned 0, which reads to the operator as "you removed her". Put her
            // back into the elite pool here (blocked list still wins, she must be a real GunData row) and say
            // once that the table and the setting disagree.
            if (!isWeaponBanner && pools.Featured != 0)
            {
                uint second = SecondUpByBanner.TryGetValue(gachaId, out uint mapped)
                    ? mapped
                    : SecondUpByBanner.GetValueOrDefault(0u);

                if (second != 0 && second != pools.Featured && dollIds.Contains(second) &&
                    !blocked.Contains(second) && !pools.Elite.Contains(second))
                {
                    pools = pools with { Elite = [.. pools.Elite.Append(second)] };
                    if (SecondUpWarned.Add((gachaId, second)))
                    {
                        Log.Warning(
                            "Gacha: second rate-up {Doll} was missing from banner {Banner}'s own pool — added it " +
                            "(the table drifted from ELMO_SECOND_UP; she still drops)", second, gachaId);
                    }
                }
            }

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

            // The player's own up-selection is the rate-up on banners whose table row names none — the standard
            // banner 1001 shows "50% chance upon elite-rarity drop" for the doll the player picked, and until P305
            // the roll ignored that choice entirely and drew uniformly from the Elite pool (P304 persisted it, this
            // is what consumes it).
            //
            // The first version of this only fired when `pools.Featured == 0`, and it never fired: `GachaBannerTable`
            // infers a featured doll for any character row that omits f30 (`featured = dollElite[0]`), so banner 1001
            // came back featuring 1015 even though the table names no rate-up at all. That inference is why every
            // elite drop was the same doll regardless of the player's pick. A selection is per banner (`UpDollId`
            // lives on that banner's row), so honouring it cannot leak into a different banner's rate-up.
            uint selectedUp = progress.UpDollId;
            if (!isWeaponBanner && selectedUp != 0 && (pools.Featured == selectedUp || pools.Elite.Contains(selectedUp)))
            {
                if (pools.Featured != selectedUp)
                {
                    pools = pools with
                    {
                        Elite = [.. pools.Elite.Where(id => id != selectedUp)],
                        Featured = selectedUp,
                    };
                }

                Log.Information("Gacha: banner {Banner} uses the player's up-selection {Doll} as the rate-up (table featured was {TableFeatured})",
                    gachaId, selectedUp, liveBanner?.Featured ?? 0);
            }

            // Disclosure rule 3: "If no rate-up item is selected, the above rules will not apply." The standard banner
            // names no rate-up of its own, so with no selection there is no 50/50 and no guarantee — and the doll the
            // decoder inferred from the head of the elite list belongs back in the uniform pool (P305).
            if (!isWeaponBanner && selectedUp == 0 && liveBanner is { FeaturedIsExplicit: false, Featured: > 0 })
            {
                pools = pools with
                {
                    Elite = [.. pools.Elite.Append(liveBanner.Featured)],
                    Featured = 0,
                };

                Log.Information("Gacha: banner {Banner} has no rate-up (nothing selected, table names none) — elites uniform",
                    gachaId);
            }

            // Per banner, not global: this is the value the client shows on the banner and the value
            // the reply's counter fields must agree with.
            int pity = GachaRules.PityFor(gachaId);

            // Aggregate weapon grants before writing: a ten-pull frequently names the same weapon
            // twice, and a per-drop lookup cannot see an insert that has not been saved yet, so the
            // second write violated IX_Items_AccountUid_ItemId and aborted the whole save.
            Dictionary<uint, int> pendingWeapons = new();

            // Weapon drops become weapon *instances*, exactly as retail does it: the drop's `relate` names
            // the new instance and SC_NewGunWeapon announces it. Granting item rows instead left the store
            // room untouched no matter how many weapons dropped -- 500 pulls and still 19 weapons.
            List<(int DropIndex, WeaponEntity Weapon)> pendingWeaponDrops = [];
            // Dolls actually created by this draw. Each one needs its own SC_NewGun: the roster push alone does
            // not register a doll as owned, and the client keeps her in "Doll(s) Not Obtained" until a relog (P504).
            List<GunEntity> grantedDolls = [];
            // P561: dolls whose duplicate conversion is in this draw's drop list. The conversion entry
            // (doll id, no item_num) makes the client drop her from the collection — she shows in
            // "Doll(s) Not Obtained" with her archives and an Unlock button — and only SC_NewGun
            // re-registers ownership (LoginHandler: "SC_Guns alone is only the list screenshot").
            HashSet<uint> convertedDolls = [];

            // The lost-50/50 flag is per banner and outlives the draw, so it is carried through the whole
            // ten-pull and written back with the counter.
            bool ssrUp = progress.SsrUp;
            Log.Information("Gacha: banner {Banner} draw of {Count} starts with ssrUp={Up}", gachaId, count, ssrUp);

            for (int i = 0; i < count; i++)
            {
                // "Every 10 accesses" counts accesses, not Elite-free streaks. Keying this to Step (which
                // resets on any Elite) meant a ten-pull containing an Elite skipped the guarantee
                // entirely: observed live as nine retired weapons plus one Elite and no Standard drop.
                bool isFloor = (progress.Pulls + 1) % 10 == 0;
                progress.Pulls++;

                uint itemId = RollOne(progress.Step, pity, pools, isFloor, isWeaponBanner,
                    GachaRules.FeaturedShareFor(gachaId), ref ssrUp, out int tier, gachaId);

                // A duplicate copy is not a second doll: retail converts it into 30 Neural Archives of
                // that doll. The doll itself still appears in the result window -- the card carries the
                // archive as an attached conversion (the small portrait badge with "30" on it) -- so the
                // drop stays the doll and the archive goes in tran_items. Sending the archive as the
                // drop instead (Phase 128-133) removed the character from the window entirely.
                if (!isWeaponBanner && tier <= 1 && owned.Contains(itemId))
                {
                    uint archiveId = ArchiveItemId(itemId, allDolls);
                    convertedDolls.Add(itemId);

                    // Same doll twice in ONE pull. The acquisition entry for her was already added earlier in
                    // this loop; appending a doll-keyed conversion AFTER it leaves the client holding the
                    // conversion as her final state, and she stays in "Doll(s) Not Obtained" at 30/30 with an
                    // Unlock button while the database has her (P504: Welrod 1063, Qiongjiu 1027). The entry
                    // order is therefore reversed for this one case — the conversion goes in front of the
                    // acquisition, so the grant is the last thing the client reads for her id.
                    bool grantedThisPull = grantedDolls.Exists(g => g.GunId == itemId);

                    // Retail's exact shape, decoded from a live Mica capture (docs Phase 139):
                    //   drop { item_id = doll, ext_items { coreItemId: 30 } }
                    // with NO item_num, NO relate, NO overflow_num and NO reason code. Sending
                    // item_num = 1 made the client treat the drop as a real grant -- NEW label, no
                    // conversion chip. An 8th+ copy additionally carries tran_items { 47: 18 }
                    // (item 47 = Redundant Pieces), which is the piece conversion.
                    UserDropCache conversion = new()
                    {
                        ItemId = itemId,
                        ExtItems = { { archiveId, ArchivesPerDuplicate } },
                    };

                    int acquisition = -1;
                    if (grantedThisPull)
                    {
                        for (int dropIdx = 0; dropIdx < resp.Drops.Count; dropIdx++)
                        {
                            if (resp.Drops[dropIdx].ItemId == itemId && resp.Drops[dropIdx].ItemNum == 1) { acquisition = dropIdx; break; }
                        }
                    }

                    if (acquisition >= 0)
                    {
                        resp.Drops.Insert(acquisition, conversion);
                        Log.Information("Gacha: doll {Doll} drawn twice in one pull; conversion placed before the acquisition so she stays owned", itemId);
                    }
                    else
                    {
                        resp.Drops.Add(conversion);
                    }

                    pendingWeapons[archiveId] = pendingWeapons.TryGetValue(archiveId, out int a)
                        ? a + (int)ArchivesPerDuplicate
                        : (int)ArchivesPerDuplicate;
                    if (tier == 0) progress.Step = 0; else progress.Step++;
                    Log.Information("Gacha: duplicate doll {Doll} shown with conversion -> {Count}x archive {Archive}",
                        itemId, ArchivesPerDuplicate, archiveId);
                    continue;
                }

                resp.Drops.Add(new UserDropCache
                {
                    ItemId = itemId,
                    ItemNum = 1,
                    Relate = 0,
                    CIPFHAHNMBM = FMMNODBGEJC.Gacha,
                });

                if (!isWeaponBanner && tier == 0)
                {
                    progress.Step = 0;
                    if (GrantDoll(uid, itemId, allDolls, owned) is GunEntity eliteDoll) grantedDolls.Add(eliteDoll);
                    Log.Information("Gacha: Elite {Doll}", itemId);
                }
                else if (!isWeaponBanner && tier == 1)
                {
                    progress.Step++;
                    if (GrantDoll(uid, itemId, allDolls, owned) is GunEntity standardDoll) grantedDolls.Add(standardDoll);
                }
                else
                {
                    // Weapon drops and weapon-banner Elites both land here: a weapon banner's Elite
                    // tier is a weapon instance, not a doll. An Elite resets the counter either way.
                    if (tier == 0) progress.Step = 0; else progress.Step++;

                    WeaponEntity weapon = new()
                    {
                        WeaponId = itemId,
                        Level = 1,
                        CurExp = 0,
                        BreakTimes = 1,
                        GunId = 0,
                        Flags = 0,
                        EquippedSkinId = 0,
                        EquippedModIds = [],
                        TimeCreated = DateTime.UtcNow,
                    };

                    db.Weapons.Add(weapon);
                    db.Entry(weapon).Property("AccountUid").CurrentValue = uid;

                    // Id is database-generated, so `relate` is filled in after SaveChanges.
                    pendingWeaponDrops.Add((resp.Drops.Count - 1, weapon));

                    if (isWeaponBanner)
                    {
                        // A weapon banner's Elite tier is a weapon, not a doll, so it shares this path.
                        if (tier == 0)
                            Log.Information("Gacha: Elite weapon {Weapon} on banner {Banner} (featured: {Featured})",
                                itemId, gachaId, !ssrUp);

                        // Disclosure rule 4: a Standard weapon also grants 12 Redundant Pieces, an
                        // Elite one 60. A Retired weapon grants 2 Withdrawal Receipts instead, which
                        // this server cannot issue yet — the item id is not in any table we can read.
                        if (tier == 3)
                        {
                            Log.Information("Gacha: retired weapon {Weapon}; 2 Withdrawal Receipts NOT granted (item id unknown)",
                                itemId);
                        }
                        else
                        {
                            uint pieces = tier == 0 ? 60u : 12u;
                            pendingWeapons[RedundantPiecesItemId] =
                                pendingWeapons.GetValueOrDefault(RedundantPiecesItemId) + (int)pieces;
                        }
                    }
                }
            }

            if (progress.Step >= pity) progress.Step = 0;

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

            progress.SsrUp = ssrUp;

            db.SaveChanges();

            // The instance ids only exist after the save, so name them on the drops the way retail does.
            foreach ((int dropIndex, WeaponEntity weapon) in pendingWeaponDrops)
                resp.Drops[dropIndex].Relate = weapon.Id;

            // The counter just moved: refresh the countdown the banner renders before the reply goes out.
            ApplyPityCounters(resp, uid, gachaId, pity, progress.Step, progress.SsrUp);

            // GachaTimes is the number of accesses in this reply, not the banner counter: the banner's
            // own countdown lives in Guarantee (Phase 141).
            resp.GachaTimes = (uint)resp.Drops.Count;

            // Tell the client about the dolls it just acquired. Without a roster update the grant is
            // real in the database but invisible in game until a relogin: the draw reply alone does
            // not add anything to the collection, so the refitting room and roster stay stale.
            List<GunEntity> ownedGuns = inventoryService.GetPlayerInventory<GunEntity>(uid).ToList();

            SC_Guns roster = new SC_Guns();
            foreach (GunEntity gun in ownedGuns)
                roster.Guns.Add(gun.ToProtoGunCharacter(tableService));

            // A doll drawn here is real in the database and on the roster, but the client only offers her Neural Helix
            // nodes (and dorm entries) when its achievement map lists her — and that map is otherwise sent only when
            // the client asks for counters, i.e. at login. Without this the new doll reads "Doll reaches level 1" on
            // every gated node until the next relog (P365, `DollUnlockSections`).
            // The refitting room builds its doll list from `SC_LobbyGetGunSetting` (P242: the client never requests it
            // on 3.0.5400, so it is pushed at login). A doll drawn after login is therefore missing from the room's own
            // list until the next relog — the room's card binder then has no costume/entry to draw (client log: NRE in
            // the `LoopGridView` item binder). Push the rebuilt setting with the roster, before the unlock map.
            SC_LobbyGetGunSetting gunSetting = LobbyHandler.BuildGunSetting(inventoryService, uid);

            SC_CountSection unlockMap = DollUnlockSections.BuildAchievementSection(ownedGuns, tableService);

            // A doll drawn mid-session brings her Affinity Key with her, and the belt only refreshes when this list is
            // pushed — the client asks for it once per connection (11137). Same class of bug as the stale roster.
            SC_PublicTalentSkillItems keyList = PublicTalentHandler.Build(inventoryService, tableService, uid, db);

            SC_GunWeapons weaponsMsg = new SC_GunWeapons();
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
            {
                weaponsMsg.Weapons.Add(weapon.ToProtoWeapon());
                if (weapon.GunId != 0) weaponsMsg.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
            }

            // Archives and weapon copies are item rows, and the client only displays counts it has been
            // told: without this the 30 Neural Archives were granted (item 10081 reached 60) while the
            // result window still showed 0.
            SC_Items itemsMsg = new();
            foreach (ItemEntity item in inventoryService.GetPlayerInventory<ItemEntity>(uid))
                itemsMsg.Items[item.ItemId] = item.Count;

            // The client only asks for cumulative info at login, so its banner map would otherwise
            // be stale while its counters advance -- and it hides banners that disagree.
            SC_GetGachaCumulativeInfo cumulative = BuildCumulativeInfo(uid);

            // New weapons are announced individually, ahead of the roster, exactly as retail orders its own
            // pull bundle (SC_NewGunWeapon before SC_GachaAcquirement).
            List<IMessage> reply =
            [
                .. pendingWeaponDrops.Select(d => (IMessage)new SC_NewGunWeapon { Weapon = d.Weapon.ToProtoWeapon() }),
                // One SC_NewGun per doll this draw actually created. The roster push alone does not register
                // ownership: without this the doll sits in "Doll(s) Not Obtained" with her archives and an
                // Unlock button until a relog, which is exactly what a test pull of Qiongjiu 1027 did (P504).
                .. grantedDolls.Where(g => !SuppressNewGun.Contains(g.GunId))
                              .Select(g => (IMessage)new SC_NewGun { Gun = g.ToProtoGunCharacter(tableService) }),
                // P561: re-assert ownership for every doll converted in this draw. Without this the conversion
                // drop is the last thing the client reads for her id and she stays "Not Obtained" until a
                // relog, even though the database (and the roster above) has her. A doll granted in the same
                // pull is already announced by the line above, so skip her here.
                .. ownedGuns.Where(g => convertedDolls.Contains(g.GunId) && !grantedDolls.Exists(d => d.GunId == g.GunId))
                            .Select(g => (IMessage)new SC_NewGun { Gun = g.ToProtoGunCharacter(tableService) }),
                roster, gunSetting, unlockMap, keyList, weaponsMsg, itemsMsg, cumulative
            ];

            if (grantedDolls.Count > 0)
                Log.Information("Gacha: announced new doll(s) {Ids}",
                    string.Join(",", grantedDolls.Select(g => g.GunId)));

            // The drop list goes out BEFORE the roster. A duplicate conversion entry names the doll with no
            // item_num, and the client applies that as "shards for a doll I do not own" — when the drops
            // arrived last they overwrote the ownership the roster had just established, and a doll acquired
            // one pull earlier fell back into "Doll(s) Not Obtained" (P504 — Krolik 1001). Sending it here,
            // after the loop has filled it and before the roster, gives the roster the last word.
            connection.SendAutoEncrypted<IMessage>(resp);
            connection.SendAutoEncrypted(reply.ToArray());

            Log.Information("Gacha: banner {Banner} drew {Count}; pity {Step}; roster now {Roster}; pools E{Elite}+up{Featured}+up2{Second}/S{Standard}/SW{StandardWeapon}/RW{Retired}",
                gachaId, resp.Drops.Count, progress.Step, roster.Guns.Count,
                pools.Elite.Count, pools.Featured, SecondUpFor(pools, gachaId),
                pools.Standard.Count, pools.StandardWeapons.Count, pools.RetiredWeapons.Count);
        }

        private GunEntity? GrantDoll(uint uid, uint itemId, List<GunData> allDolls, HashSet<uint> owned)
        {
            if (owned.Contains(itemId)) return null;
            GunData? doll = allDolls.FirstOrDefault(d => d.Id == itemId);
            if (doll is null) return null;

            GunEntity gun = GunService.CreateDefault(doll, level: 1, tableService);

            // Keep the doll's own default costume (`GunData.f38`, which CreateDefault already copied) and do
            // NOT substitute a CostumeData row. P505 measured this the hard way: Ksenia 1036 breaks the whole
            // refitting-room grid when her record carries the CostumeData row 1103601 (`Skin_0002`) and renders
            // perfectly with f38 = 1103600, which has no CostumeData row at all. The grid aborts on the first
            // item whose portrait cannot be resolved, so one wrong costume id blanks the entire rail and drops
            // the frame rate to 4-5 fps.
            //
            // The old comment here claimed the f38 form "never appears in the refitting room" and substituted
            // the CostumeData row for that reason. That observation was made while the hardcoded 1082 doll
            // fixture was still being sent on every pull (removed in P504), so it was measuring the fixture,
            // not the costume.
            CostumeData? costume = tableService.GetTable<CostumeData>()
                .FirstOrDefault(c => c.Id == gun.CostumeId);

            if (gun.CostumeId == 0)
            {
                // A zero costume broke the room outright; fall back to any row that names this doll.
                CostumeData? anyRow = tableService.GetTable<CostumeData>()
                    .Where(c => c.ModelConfigId == itemId)
                    .OrderBy(c => c.Sequence)
                    .FirstOrDefault();

                if (anyRow is not null)
                {
                    gun.CostumeId = anyRow.Id;
                    Log.Warning("Gacha: doll {GunId} has no default costume; using CostumeData row {CostumeId}",
                        itemId, anyRow.Id);
                }
            }
            else if (costume is null)
            {
                Log.Information("Gacha: doll {GunId} keeps f38 costume {CostumeId} (no CostumeData row — expected)",
                    itemId, gun.CostumeId);
            }

            gunService.AddGun(uid, gun);
            owned.Add(itemId);

            // The doll is created at the affinity cap, so her Affinity Key is already listable — the key list is
            // rebuilt and pushed in the draw bundle below (see `keyList`).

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

            return gun;
        }

        private static int WeaponTier(GunWeaponData weapon)
        {
            string code = weapon.ResCode ?? string.Empty;
            if (code.EndsWith("_5")) return 5;
            if (code.EndsWith("_4")) return 4;
            if (code.EndsWith("_3")) return 3;
            return 0;
        }

        /// <summary>
        /// Elite chance for the next pull: the banner's base rate, ramping to <c>1.0</c> at its cap.
        /// Character banners ramp from 58 (P132); weapon banners ramp from 50 and cap at 70 — both
        /// quoted verbatim on their own disclosure screens ("after 50 consecutive accesses … with a
        /// guarantee of receiving an Elite Weapon by the 70th access").
        /// </summary>
        private static double EliteRateFor(int sinceElite, int pity, bool weaponBanner)
        {
            double baseRate = weaponBanner ? GachaRules.WeaponEliteRate : GachaRules.EliteRate;
            int rampStart = weaponBanner ? GachaRules.WeaponSoftPityStart : GachaRules.SoftPityStart;

            if (sinceElite >= pity - 1) return 1.0;
            if (sinceElite < rampStart) return baseRate;

            return baseRate
                 + (1.0 - baseRate) * (sinceElite - (rampStart - 1))
                 / (double)(pity - rampStart + 1);
        }

        /// <summary>
        /// The featured/unfeatured split, plus the guarantee that follows losing it.
        /// </summary>
        /// <remarks>
        /// Half of all Elite hits on a character banner are the banner's featured doll and half come from
        /// the seven/eight standards — but a loss is not free: it arms <paramref name="ssrUp"/>, and the
        /// next Elite on that banner is the featured one outright. Retail states this on the banner
        /// itself. Weapon banners are the same mechanic with a 75 % share instead of 50 % ("Accounts for
        /// Elite Weapon, with a drop rate of 75%"), and the same lost-rate-up guarantee ("If the Elite
        /// Weapon obtained is not the featured one … the next Elite Weapon obtained will be the featured
        /// one"). A banner with no rate-up never arms the flag.
        /// </remarks>
        /// <summary>
        /// A second doll that shares the rate-up with the banner's featured doll, so one card can carry two
        /// dolls at even odds inside the featured share (`ELMO_SECOND_UP=1079`).
        /// </summary>
        /// <remarks>
        /// A `GachaData` row has exactly one featured doll (f30), and the client renders its card from that
        /// row — so the only place two dolls can be "rate-up" together is here, at the moment the elite tier
        /// is resolved. With the banner's share at 50 %, each doll gets 25 % of every elite hit, against
        /// ~5.5 % for the eight other elites. Used for the Asteria experiment (P505): Koleda kept being the
        /// rate-up while Asteria sat in the pool, which made collecting both a lottery. Set it to a doll that
        /// is NOT in the banner's pool and it is ignored, so a stale env var cannot invent a doll.
        /// </remarks>
        /// <summary>
        /// Per-banner second rate-up doll: `ELMO_SECOND_UP=246001:1079,257001:1082` pairs a doll with the banner
        /// it shares, and a bare id (`ELMO_SECOND_UP=1079`) still means "any banner whose pool contains it".
        /// </summary>
        private static readonly Dictionary<uint, uint> SecondUpByBanner = ReadSecondUp();

        /// <summary>One warning per (banner, doll) when the table's pool had to be repaired (P552).</summary>
        private static readonly HashSet<(uint Banner, uint Doll)> SecondUpWarned = [];

        private static Dictionary<uint, uint> ReadSecondUp()
        {
            string raw = Environment.GetEnvironmentVariable("ELMO_SECOND_UP") ?? string.Empty;
            Dictionary<uint, uint> map = [];

            foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] halves = part.Split(':');
                if (halves.Length == 2 && uint.TryParse(halves[0], out uint banner) && uint.TryParse(halves[1], out uint doll) && doll != 0)
                {
                    map[banner] = doll;
                }
                else if (halves.Length == 1 && uint.TryParse(part, out uint anyBanner) && anyBanner != 0)
                {
                    map[0] = anyBanner;   // banner 0 = "any banner this doll is pooled on"
                }
            }

            Log.Information(map.Count == 0
                ? "Gacha: single rate-up (ELMO_SECOND_UP unset)"
                : "Gacha: second rate-up configured [{Pairs}] (ELMO_SECOND_UP)",
                string.Join(", ", map.Select(kv => kv.Key == 0 ? $"any:{kv.Value}" : $"{kv.Key}:{kv.Value}")));
            return map;
        }

        private static uint SecondUpFor(GachaPools pools, uint gachaId)
        {
            // The banner row names its rate-ups (f27). ELMO_SECOND_UP still wins when set, so the env var
            // remains usable for probing a banner whose data has not been touched.
            if (SecondUpByBanner.TryGetValue(gachaId, out uint configured) ||
                SecondUpByBanner.TryGetValue(0, out configured))
            {
                return configured != pools.Featured && pools.Elite.Contains(configured) ? configured : 0;
            }

            if (GachaBannerTable.Find(gachaId) is not { } banner) return 0;

            foreach (uint id in banner.RateUpElites)
            {
                if (id != pools.Featured && pools.Elite.Contains(id)) return id;
            }

            return 0;
        }

        private static uint FeaturedPick(GachaPools pools, uint gachaId)
        {
            uint second = SecondUpFor(pools, gachaId);
            return second != 0 && Random.Shared.Next(2) == 0 ? second : pools.Featured;
        }

        private static uint PickElite(GachaPools pools, ref bool ssrUp, double featuredShare, uint gachaId)
        {
            uint fallbackPick = pools.Elite.Count > 0
                ? pools.Elite[Random.Shared.Next(pools.Elite.Count)]
                : FallbackElite[0];

            if (pools.Featured == 0)
            {
                ssrUp = false;
                return fallbackPick;
            }

            bool guaranteed = ssrUp;
            bool won = Random.Shared.NextDouble() < featuredShare;
            if (guaranteed || won)
            {
                ssrUp = false;
                uint picked = FeaturedPick(pools, gachaId);
                Log.Information("Gacha pick: banner {Banner} featured {Featured} -> {Picked} ({Why}); ssrUp now false",
                    gachaId, pools.Featured, picked, guaranteed ? "guarantee honoured" : "won the 50/50");
                return picked;
            }

            ssrUp = true;
            Log.Information("Gacha pick: banner {Banner} featured {Featured} -> {Picked} (lost the 50/50); ssrUp armed",
                gachaId, pools.Featured, fallbackPick);
            return fallbackPick;
        }

        private static uint PickStandardDoll(GachaPools pools) =>
            pools.Standard[Random.Shared.Next(pools.Standard.Count)];

        /// <summary>
        /// A Standard weapon. On a weapon banner the disclosure names a rate-up group that "accounts for
        /// Standard Weapon, with a drop rate of 75%", so 75 % of these hits land inside that group and the
        /// rest come from the remaining standards.
        /// </summary>
        private static uint PickStandardWeapon(GachaPools pools)
        {
            if (pools.StandardRateUp.Count > 0 && Random.Shared.NextDouble() < GachaRules.WeaponFeaturedShare)
                return pools.StandardRateUp[Random.Shared.Next(pools.StandardRateUp.Count)];

            return pools.StandardWeapons.Count > 0
                ? pools.StandardWeapons[Random.Shared.Next(pools.StandardWeapons.Count)]
                : pools.RetiredWeapons[Random.Shared.Next(Math.Max(1, pools.RetiredWeapons.Count))];
        }

        /// <summary>
        /// One pull, at the retail base rates: Elite 0.6 %, Standard Doll 3 %, Standard Weapon 3 %,
        /// Retired Weapon 93.4 %, with the Elite chance ramping from 58 to the banner's pity cap.
        ///
        /// The every-10th-access guarantee is a **rarity floor**: a retired weapon in that slot is
        /// upgraded to a Standard (doll or weapon, 50/50). It is not a second roll from the 4★+ pool —
        /// an Elite on the guaranteed slot still has to come from the normal rate or from pity.
        /// Measured over 400 k pulls, a re-rolling floor lifts the overall Elite rate to ~2.38 %, while
        /// upgrade-only reproduces the 1.89 % this build's own disclosure states.
        /// </summary>
        private static uint RollOne(int sinceElite, int pity, GachaPools pools, bool isFloor, bool weaponBanner,
            double featuredShare, ref bool ssrUp, out int tier, uint gachaId)
        {
            double elite = EliteRateFor(sinceElite, pity, weaponBanner);
            double roll = Random.Shared.NextDouble();

            if (elite >= 1.0 || roll < elite) tier = 0;
            else if (weaponBanner) tier = roll < elite + GachaRules.WeaponStandardRate ? 2 : 3;
            else if (roll < elite + GachaRules.StandardDollRate) tier = 1;
            else if (roll < elite + GachaRules.StandardDollRate + GachaRules.StandardWeaponRate) tier = 2;
            else tier = 3;

            // The every-10th-access guarantee is a rarity floor: a Retired Weapon in that slot is
            // upgraded to Standard (a Standard weapon on a weapon banner, doll-or-weapon elsewhere).
            if (isFloor && tier == 3)
                tier = weaponBanner || Random.Shared.Next(2) == 0 ? 2 : 1;

            switch (tier)
            {
                case 0:
                    return PickElite(pools, ref ssrUp, featuredShare, gachaId);
                case 1:
                    return PickStandardDoll(pools);
                case 2:
                    return PickStandardWeapon(pools);
                default:
                    if (pools.RetiredWeapons.Count > 0) return pools.RetiredWeapons[Random.Shared.Next(pools.RetiredWeapons.Count)];

                    // Retail has 93.4 % of pulls in this band, so an empty table must not throw: fall
                    // back to the nearest tier that exists rather than returning nothing.
                    return PickStandardWeapon(pools);
            }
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
                    // The banner's own disclosed limit. The legacy 50 here came from the CN capture and
                    // belongs to the special banner type, not to a character banner (80).
                    Limit = (uint)GachaRules.PityFor(request.GachaId),
                },
                GachaDetails = new GachaDetails
                {
                    GroupCounter =
                    {
                        { request.GachaId != 0 ? request.GachaId : 234001,
                          (uint)GachaRules.PityFor(request.GachaId) }
                    },
                    Limit =
                    {
                        { request.GachaId != 0 ? request.GachaId : 234001,
                          (uint)GachaRules.PityFor(request.GachaId) }
                    },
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
                    Exp = 0,   // fresh doll: no exp within the level (P312)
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
            // True when the standard path already sent the drops ahead of the roster, so the tail bundle
            // below must not repeat them.
            bool dropsSentEarly = false;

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
                    //
                    // DrawStandardBanner fills `gachaAqu.Drops` and sends it itself, immediately before the
                    // roster (drops first, roster last). Nothing to send here — and nothing may be sent here,
                    // because before the draw the object still holds the old canned drop list, which is how a
                    // ten-pull once showed Cecilia 1082 on the result screen while Koleda was the doll actually
                    // granted.
                    DrawStandardBanner(connection, request.GachaId, 10, gachaAqu);
                    gachaAquirementResp = null;
                    dropsSentEarly = true;
            }

            // Diagnostic (ELMO_GACHA_MINIMAL=1): send only the acquisition, dropping the other
            // ~19 sync messages. Used to bisect which message makes the client log
            // "服务器返回[移除]了一个不存在/未存储的人形". Defaults off.
            if (Environment.GetEnvironmentVariable("ELMO_GACHA_MINIMAL") == "1")
            {
                Log.Information("Gacha: minimal reply (acquisition only)");
                connection.SendAutoEncrypted<IMessage>(gachaAquirementResp);
                return;
            }

            //"9B 00 00 61 0C"
            List<IMessage> tail =
            [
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
                    playerStatusCounterSync15,
                    // The 1082 fixture that used to sit here (SC_NewGun / SC_NewGunWeapon / SC_GunWeaponBelong /
                    // AddIndex 10+13+20 for doll 1082 and weapon 11048) was replayed from an early capture and sent on
                    // every pull: it told the client a doll she does not own was acquired, which is what broke the
                    // refitting room's grid and greyed Combat Start (P503), and it is why a drawn doll never registered
                    // (P504). Real grants are announced from `grantedDolls` in the standard path.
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

                    commonQuestCountUpdate,
                    resourceUpdate,
                    addIndex15,
                    outfitCollectionScoreUpdate,
                    addIndex16,
                    outfitCollectionScoreUpdate2,
                    commonQuestCountUpdate2
            ];

            if (!dropsSentEarly && gachaAquirementResp is not null) tail.Insert(0, gachaAquirementResp);
            connection.SendAutoEncrypted(tail.ToArray());
        }

    }
}
