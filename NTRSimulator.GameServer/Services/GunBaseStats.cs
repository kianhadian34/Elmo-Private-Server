using System;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// A doll's own base stat block — the numbers the client prints in "Unit Information".
    /// </summary>
    /// <remarks>
    /// <para>
    /// The block is <c>ceil(level-1 stat × growth[stat] × curve(level)/curve(60))</c>. Every figure in that expression is
    /// measured, not assumed, from two verified level-60 dolls whose refitting-room panels reconcile exactly:
    /// </para>
    /// <list type="bullet">
    /// <item>Groza <c>1017</c>, level 1 <c>62 / 244 / 68</c> → level 60 <c>539 / 1981 / 553</c></item>
    /// <item>Nemesis <c>1008</c>, level 1 <c>81 / 204 / 57</c> → level 60 <c>703 / 1656 / 463</c></item>
    /// </list>
    /// <para>
    /// Each growth constant is the value that satisfies <b>both</b> dolls under a ceiling — the intersection of the
    /// intervals <c>ceil(base × K) = target</c> admits for each pair — so neither is a curve fit and neither leaves any
    /// residual on the data we hold. The intervals are under 0.05 % wide, so any doll lands within a point.
    /// </para>
    /// <para>
    /// <b>Pow grows faster than MaxHp/ShieldArmor, and that is not a mistake.</b> HP and DEF share ≈ 1.168 on top of the
    /// level curve; Pow carries ≈ 1.249. That split is exactly why one level curve could never reproduce the panel, and
    /// it is the trap that cost P391–P397.
    /// </para>
    /// <para>
    /// No table carries these blocks: all 1,580 game tables were scanned for a row containing <c>539 ∧ 1981 ∧ 553</c>,
    /// and for anything holding either implied factor — none exists. The client derives them, so they are modelled here
    /// rather than stored per doll.
    /// </para>
    /// </remarks>
    internal static class GunBaseStats
    {
        /// <summary>The level the growth constants are defined at.</summary>
        public const int AnchorLevel = 60;

        /// <summary>Level-60 growth over the level-1 stat, per attribute: Pow, MaxHp, ShieldArmor.</summary>
        /// <remarks>
        /// <para>
        /// Each was chosen inside the interval its verified pairs allow, and every one of them reproduces its dolls
        /// with <b>zero</b> residual:
        /// </para>
        /// <list type="bullet">
        /// <item>Pow 4★ <c>(8.677419, 8.679012]</c> — from Groza 62→539 and Nemesis 81→703.</item>
        /// <item>Pow 5★ <c>(8.706522, 8.717391]</c> — from Phaetusa (doll 1060) 92→802.</item>
        /// <item>MaxHp <c>(8.114754, 8.117647]</c> — Groza 244→1981, Nemesis 204→1656, Phaetusa 245→1989.</item>
        /// <item>ShieldArmor <c>(8.117647, 8.122807]</c> — Groza 68→553, Nemesis 57→463, Phaetusa 65→528.</item>
        /// </list>
        /// <para>
        /// <b>Only Pow depends on rarity.</b> MaxHp and ShieldArmor hold across all three dolls regardless of star, but
        /// the 4★ and 5★ Pow intervals do not overlap — Phaetusa's 802 is unreachable under any Pow constant that fits
        /// the two 4★ dolls (they cap at 8.679, which yields 799 for her).
        /// </para>
        /// <para>
        /// The 5★ Pow constant rests on a single verified doll, so it is provisional: the spread between the two 4★
        /// dolls shows ~0.17 % of per-doll variation exists, and a second 5★ would confirm or correct it. Treat 5★
        /// Pow as accurate to roughly ±0.4 % until then.
        /// </para>
        /// </remarks>
        private const double PowGrowthFourStar = 8.678215850258862;
        private const double PowGrowthFiveStar = 8.711956521739130;
        private const double MaxHpGrowth = 8.116200578592093;
        private const double ArmorGrowth = 8.120227038183694;

        /// <summary>The doll's base stat at level 60, derived from its level-1 stat.</summary>
        /// <param name="attributeId">1 Pow, 2 MaxHp, 4 ShieldArmor.</param>
        /// <param name="level1Stat">The doll's level-1 value for that attribute.</param>
        /// <param name="fiveStar">The doll's rarity, from <c>GunData</c> field 15 — only Pow depends on it.</param>
        public static double AtAnchorLevel(int attributeId, ulong level1Stat, bool fiveStar)
        {
            double growth = attributeId switch
            {
                1 => fiveStar ? PowGrowthFiveStar : PowGrowthFourStar,
                2 => MaxHpGrowth,
                _ => ArmorGrowth,
            };

            return Math.Ceiling(level1Stat * growth);
        }

        /// <summary>The Remoulding Pattern's flat Pow at a maxed pattern.</summary>
        /// <remarks>
        /// Measured identical on both verified dolls — Groza <c>231 / 231 / 616</c> and Nemesis <c>231 / 231 / 616</c> —
        /// so it belongs to the maxed pattern rather than to the doll. It appears in no table (<c>231 ∧ 616</c> returns
        /// zero rows across all 1,580), because the client derives it from the pattern index alone.
        /// </remarks>
        public const ulong PatternPow = 231;

        /// <inheritdoc cref="PatternPow"/>
        public const ulong PatternMaxHp = 616;

        /// <inheritdoc cref="PatternPow"/>
        public const ulong PatternArmor = 231;

        /// <summary>The pattern index at which the pattern flats apply.</summary>
        public const uint MaxPatternIndex = 60;
    }
}
