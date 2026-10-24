namespace NTRSimulator.GameServer.Services
{
    using Microsoft.EntityFrameworkCore;
    using NTRSimulator.Database.Core;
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
        public const double EliteRate = 0.006;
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
        };

        /// <summary>Pity for a banner: its own disclosed value, character banners otherwise.</summary>
        public static int PityFor(uint gachaId) =>
            PityByBanner.TryGetValue(gachaId, out int pity) ? pity : CharacterPity;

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
        public static IReadOnlyList<uint> StandardElitesFor(uint gachaId) =>
            StandardElitesByBanner.TryGetValue(gachaId, out uint[]? pool) ? pool : StandardElites;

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

        /// <summary>The featured doll for a banner, or 0 when the banner has no rate-up.</summary>
        public static uint FeaturedFor(uint gachaId) =>
            FeaturedByBanner.TryGetValue(gachaId, out uint doll) ? doll : 0;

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
        public static uint Remaining(NTRSimulatorDbContext db, uint uid, uint gachaId)
        {
            if (uid == 0) return (uint)PityFor(gachaId);

            int step = db.GachaProgress
                .Where(p => EF.Property<uint>(p, "AccountUid") == uid && p.GachaId == gachaId)
                .Select(p => p.Step)
                .FirstOrDefault();

            return (uint)Math.Max(0, PityFor(gachaId) - step);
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
