namespace ElmoSimulator.GameServer.Services
{
    using Microsoft.EntityFrameworkCore;
    using ElmoSimulator.Database.Core;
    using System;
    using System.Linq;

    /// <summary>
    /// Retail distribution for a character ("Targeted Procurement") banner, and the per-banner pity
    /// counter, kept in one place so the draw, the reply's counter fields and <c>SC_Record</c> cannot
    /// drift apart.
    ///
    /// The percentages in the client's own disclosure are per-pull <b>base</b> rates:
    /// Elite 0.6 %, Standard Doll 3 %, Standard Weapon 3 %, Retired Weapon 93.4 %. The "overall"
    /// figures on the same screen (Elite 1.89 %, Standard ~13 %, Retired 85.11 %) are the result of
    /// the every-10th-access guarantee plus the 58-to-80 pity ramp — implementing those numbers as
    /// per-pull base rates (which is what this server used to do) hands out Elites roughly three
    /// times faster than retail.
    ///
    /// Scope notes for this server: pulls are free and every character banner is permanently open,
    /// so currency accounting, banner windows and featured carry-over are deliberately not modelled.
    /// </summary>
    public static class GachaRules
    {
        // ==== NTR overrides (this server's own tuning, not retail) ====
        // Elite doll chance per pull. Retail discloses 0.6 %; this server intentionally runs 20 % on every
        // character and standard banner, at the account owner's request, so that Elites are actually reachable
        // while testing. The 58→80 pity ramp and the 10th-access floor are unchanged and still apply on top.
        public const double EliteRate = 0.20;
        public const double StandardDollRate = 0.03;
        public const double StandardWeaponRate = 0.03;

        /// <summary>Consecutive non-Elite pulls after which the Elite chance starts to ramp.</summary>
        public const int SoftPityStart = 58;

        /// <summary>Pity cap for character banners.</summary>
        public const int CharacterPity = 80;

        // Banners that disclose a different counter. Everything else is treated as a character banner.
        private static readonly Dictionary<uint, int> PityByBanner = new()
        {
            [4001] = 50,   // special type — the 50 in the legacy capture belongs here, not to characters
            [1001] = 79,   // standard-type banners, as advertised by SC_Record
            [1101] = 79,
            [4101] = CharacterPity,
            [168001] = CharacterPity,
            [221001] = 100, // outfit/skin banner
            // Weapon banners: the disclosure says "guaranteed by the 70th access", and 70 is what the
            // ramp is built to hit. Note the table's own `GachaData.ssr_times` says 80 here and 70 on
            // the character banners — the disclosure is the spec, and the two values are simply
            // swapped between the two banner types in that field.
            [249001] = WeaponPity,
            [202001] = WeaponPity,
            [210001] = WeaponPity,
        };

        /// <summary>Pity for a banner: its own disclosed value, character banners otherwise.</summary>
        /// <remarks>
        /// The live table decides between the two types: a weapon banner caps at 70, everything else at 80.
        /// `GachaData.ssr_times` is deliberately ignored — it holds 80 on weapon banners and 70 on character
        /// banners, the inverse of both disclosures (P149).
        /// </remarks>
        public static int PityFor(uint gachaId)
        {
            if (PityByBanner.TryGetValue(gachaId, out int pity)) return pity;
            return GachaBannerTable.Find(gachaId) is { IsWeaponBanner: true } ? WeaponPity : CharacterPity;
        }

        /// <summary>
        /// The non-featured half of a character banner's Elite pool, per banner, copied from that
        /// banner's own rate-disclosure screen — <c>GachaData.f22</c>, the <c>5:</c> list, first entry
        /// is the featured doll.
        /// </summary>
        /// <remarks>
        /// The pool is curated, not derived from rarity: this build's <c>GunData</c> marks 52 dolls as
        /// rarity 5 and 45 of them are limited, so sweeping every rarity-5 row put limited dolls on
        /// unrelated banners (observed: Mechty from the Phaetusa banner).
        ///
        /// It is **per banner** because it changes between rotations. The banners this project shipped
        /// against (168001 Phaetusa, 162001) disclose seven standards; every character banner in the
        /// October rotation (248001, 201001, 209001) discloses **eight** — 1049 has joined the
        /// permanent pool. Using one list for both would silently deny 1049 on the current banners and
        /// split 0.6 % over the wrong number of names.
        /// </remarks>
        private static readonly uint[] StandardElitesSeven = [1015, 1021, 1025, 1027, 1029, 1033, 1043];
        private static readonly uint[] StandardElitesEight = [1015, 1021, 1025, 1027, 1029, 1033, 1043, 1049];

        /// <summary>The default pool — what the banners this project shipped against disclose.</summary>
        public static readonly uint[] StandardElites = StandardElitesSeven;

        private static readonly Dictionary<uint, uint[]> StandardElitesByBanner = new()
        {
            [248001] = StandardElitesEight,   // Mityl
            [201001] = StandardElitesEight,   // Liushih
            [209001] = StandardElitesEight,   // Cheyanne
            [4101] = StandardElitesEight,     // standard Procurement (type 5; no featured doll)
        };

        /// <summary>The standards half of this banner's Elite pool.</summary>
        public static IReadOnlyList<uint> StandardElitesFor(uint gachaId)
        {
            if (GachaBannerTable.Find(gachaId) is { DollElite.Count: > 0 } banner) return banner.DollElite;
            return StandardElitesByBanner.TryGetValue(gachaId, out uint[]? pool) ? pool : StandardElites;
        }

        /// <summary>Share of Elite hits that land on the banner's featured doll — the "50/50".</summary>
        public const double FeaturedShare = 0.5;

        /// <summary>Banner id → the doll it features (its rate-up). Absent = a banner with no rate-up.</summary>
        private static readonly Dictionary<uint, uint> FeaturedByBanner = new()
        {
            [168001] = 1060,   // Phaetusa — confirmed in game (pull request carried gachaId 168001)
            [248001] = 1077,   // Mityl     — GachaData f30 = 1077, f32 = MitylSSR01_GunGetShow
            [201001] = 1072,   // Liushih   — f30 = 1072, f32 = LiushihSSR01_GunGetShow
            [209001] = 1070,   // Cheyanne  — f30 = 1070, f32 = CheyanneSSR01_GunGetShow
        };

        // ================= weapon banners ("Military Upgrade", GachaData f4 == 4) =================

        /// <summary>Base chance of an Elite weapon per access, from the banner's own disclosure.</summary>
        public const double WeaponEliteRate = 0.007;

        /// <summary>Base chance of a Standard weapon per access — the 7 % line on the same screen.</summary>
        public const double WeaponStandardRate = 0.07;

        /// <summary>Share of Elite-weapon hits that land on the featured weapon ("drop rate of 75%").</summary>
        public const double WeaponFeaturedShare = 0.75;

        /// <summary>
        /// Consecutive non-Elite accesses after which a weapon banner starts to ramp. The disclosure says
        /// "after 50 consecutive accesses", where the character banners say 58.
        /// </summary>
        public const int WeaponSoftPityStart = 50;

        /// <summary>An Elite weapon is guaranteed by this access ("by the 70th access").</summary>
        public const int WeaponPity = 70;

        /// <summary>One weapon banner's pools, every list read from that banner's own <c>GachaData</c> row.</summary>
        public sealed record WeaponPool(
            uint Featured,
            IReadOnlyList<uint> Elite,
            IReadOnlyList<uint> Standard,
            IReadOnlyList<uint> Retired,
            IReadOnlyList<uint> StandardRateUp);

        /// <summary>
        /// The parts of the three live weapon banners' pools that do not differ between them — `<c>f23</c>`
        /// `5:`/`4:`/`3:` tails, in table order.
        /// </summary>
        private static readonly uint[] WeaponEliteTail =
            [11016, 11020, 11038, 11044, 11047, 10333, 10433, 10493];

        private static readonly uint[] WeaponStandardTail =
            [11007, 11014, 10362, 10382, 11015, 11023, 11040, 11031, 11049, 11021, 11026, 11037, 11043, 11046, 10332, 10432, 10492];

        private static readonly uint[] WeaponRetiredTail =
            [11022, 11009, 11010, 11008, 11030, 11039, 11017, 11024, 11036, 11042, 11045, 11048, 10331, 10361, 10381, 10431, 10491];

        private static WeaponPool MakeWeaponPool(uint featured, uint standardHead, uint retiredHead, uint[] standardRateUp) =>
            new(featured,
                [featured, .. WeaponEliteTail],
                [standardHead, .. WeaponStandardTail],
                [retiredHead, .. WeaponRetiredTail],
                standardRateUp);

        /// <summary>
        /// The three weapon banners on the October rail. Each carries that doll's signature weapon as the
        /// featured Elite (`f29`'s `5:` id, also the first entry of `f23`'s `5:` list) and a 4★/3★ variant of
        /// it at the head of the Standard and Retired pools — everything else is shared.
        /// </summary>
        private static readonly Dictionary<uint, WeaponPool> WeaponPools = new()
        {
            [249001] = MakeWeaponPool(10773, 10772, 10771, [10772, 11007, 11014]),   // Mityl's weapon banner
            [202001] = MakeWeaponPool(10723, 10722, 10721, [10722, 10382, 10362]),   // Liushih's
            [210001] = MakeWeaponPool(10703, 10702, 10701, [10702, 10382, 10362]),   // Cheyanne's
        };

        public static bool IsWeaponBanner(uint gachaId) =>
            GachaBannerTable.Find(gachaId) is { } banner
                ? banner.IsWeaponBanner
                : WeaponPools.ContainsKey(gachaId);

        public static WeaponPool? WeaponPoolFor(uint gachaId)
        {
            if (GachaBannerTable.Find(gachaId) is { IsWeaponBanner: true } banner)
                return new WeaponPool(banner.Featured, banner.WeaponElite, banner.WeaponStandard,
                    banner.WeaponRetired, banner.WeaponRateUp);

            return WeaponPools.TryGetValue(gachaId, out WeaponPool? pool) ? pool : null;
        }

        /// <summary>The whole live row, when the client's table could be read.</summary>
        public static GachaBanner? BannerFor(uint gachaId) => GachaBannerTable.Find(gachaId);

        /// <summary>Disclosed share of Elite hits that land on the featured item.</summary>
        public static double FeaturedShareFor(uint gachaId)
        {
            if (GachaBannerTable.Find(gachaId) is { FeaturedShare: > 0 } banner) return banner.FeaturedShare;
            return WeaponPools.ContainsKey(gachaId) ? WeaponFeaturedShare : FeaturedShare;
        }

        /// <summary>The featured doll for a banner, or 0 when the banner has no rate-up.</summary>
        public static uint FeaturedFor(uint gachaId)
        {
            if (GachaBannerTable.Find(gachaId) is { } banner) return banner.Featured;
            return FeaturedByBanner.TryGetValue(gachaId, out uint doll) ? doll : 0;
        }

        /// <summary>
        /// Remaining accesses before this banner guarantees an Elite: the banner's pity limit minus the
        /// player's current Elite-free streak.
        /// </summary>
        /// <remarks>
        /// This is the number the client prints on the banner — "N access(es) will guarantee obtaining an
        /// Elite Item" — read from <c>SC_Record.guarantee</c> at login and from
        /// <c>SC_GachaAcquirement.guarantee</c> after every draw. Retail's own capture carries one entry
        /// per banner and the value is a countdown, not a limit: untouched banners sit at their limit,
        /// the banner the player was 56 pulls into sat at 24, and the entry reset to 79 (limit minus the
        /// pull that produced the Elite) once one dropped.
        ///
        /// The canned per-banner table this server used to send was a snapshot of those limits, so the
        /// displayed number never moved: it showed 60 on a banner with an 80 limit while the real counter
        /// advanced underneath it.
        /// </remarks>
        public static uint Remaining(ElmoSimulatorDbContext db, uint uid, uint gachaId)
        {
            if (uid == 0) return (uint)PityFor(gachaId);

            int step = db.GachaProgress
                .Where(p => EF.Property<uint>(p, "AccountUid") == uid && p.GachaId == gachaId)
                .Select(p => p.Step)
                .FirstOrDefault();

            return (uint)Math.Max(0, PityFor(gachaId) - step);
        }

        /// <summary>
        /// Remaining accesses for many banners at once. The whole live rail is served (P150), so a
        /// per-banner query here would be ~190 round trips on every login and every pull.
        /// </summary>
        public static Dictionary<uint, uint> RemainingFor(ElmoSimulatorDbContext db, uint uid, IEnumerable<uint> banners)
        {
            List<uint> ids = [.. banners];

            Dictionary<uint, int> steps = uid == 0
                ? []
                : db.GachaProgress
                    .Where(p => EF.Property<uint>(p, "AccountUid") == uid && ids.Contains(p.GachaId))
                    .Select(p => new { p.GachaId, p.Step })
                    .ToDictionary(x => x.GachaId, x => x.Step);

            Dictionary<uint, uint> result = [];
            foreach (uint id in ids)
            {
                steps.TryGetValue(id, out int step);
                result[id] = (uint)Math.Max(0, PityFor(id) - step);
            }

            return result;
        }

        /// <summary>
        /// The complete Elite pool a banner may yield: its featured doll plus the seven standard SSRs.
        /// Used for logging and for the pool-size check; the draw itself rolls the featured doll
        /// against <see cref="StandardElitesFor"/> so the 50/50 stays exactly 50/50.
        /// </summary>
        public static IReadOnlyList<uint> ElitePoolFor(uint gachaId)
        {
            uint featured = FeaturedFor(gachaId);
            IReadOnlyList<uint> standards = StandardElitesFor(gachaId);
            return featured == 0 ? standards : [featured, .. standards];
        }

        /// <summary>
        /// Archive ("Neural Archive" / core item) for a doll. <c>GunData.CoreItemId</c> is authoritative
        /// — Groza 1017 → 4017, Nemesis 1008 → 4008, i.e. the 4xxx series for every row in this build.
        ///
        /// The previous formula, <c>doll × 10 + 1</c>, produced ids like 10171 that exist in no table, so
        /// archive grants silently did nothing; worse, some of them collide with the weapon id space
        /// (Littara's 10381 is also <c>Weapon_Galil_3</c>), which inflated a real weapon's count instead.
        /// </summary>
        public static uint ArchiveItemId(uint dollId, uint coreItemId) =>
            coreItemId != 0 ? coreItemId : dollId + 3000;
    }
}
