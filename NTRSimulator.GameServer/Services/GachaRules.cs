namespace NTRSimulator.GameServer.Services
{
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
