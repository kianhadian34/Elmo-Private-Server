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
        /// MaxHp and ShieldArmor are <b>constants</b>. Pow is not: it is <c>base + perTier × growthTier</c>, where the
        /// tier is field 7 of the doll's own <c>PropertyData</c> row (the six values 400 / 500 / 600 / 700 / 800 / 900).
        /// </para>
        /// <para>
        /// That structure is not a fit — it is what the verified data forces:
        /// </para>
        /// <list type="bullet">
        /// <item>Groza <c>1017</c> — Pow 62, tier 600 → 539</item>
        /// <item>Nemesis <c>1008</c> — Pow 81, tier 400 → 703</item>
        /// <item>Phaetusa <c>1060</c> — Pow 92, tier 900 → 802</item>
        /// </list>
        /// <para>
        /// Solving <c>ceil(pow × (base + perTier × tier)) = target</c> for MaxHp and ShieldArmor across all three dolls
        /// returns <c>perTier = 0</c> <b>exactly</b> — neither is tier-sensitive. For Pow it does not, which is the whole
        /// reason ATK was the only stat whose growth "differed per doll".
        /// </para>
        /// <para>
        /// Rarity (`GunData` field 15) is <b>not</b> the driver: both rarities span every tier, and P403's two-constant
        /// rarity split was an artefact of the first three dolls sampled.
        /// </para>
        /// <para>
        /// <b>Open:</b> three dolls bound but do not pin these two constants — <c>perTier</c> is only constrained to
        /// <c>[5.51e-5, 1.014e-4]</c>, which moves any prediction by at most ~2 points. A doll whose tier is 400 or 500
        /// (5★) resolves it: the model predicts 841–842 for tier 400 where a rarity split would predict 846. The values
        /// below sit mid-range, so every doll is currently accurate to a point or two.
        /// </para>
        /// </remarks>
        private const double PowGrowthBase = 8.641310;

        /// <summary>Additional Pow growth per unit of the doll's tier (field 7).</summary>
        private const double PowGrowthPerTier = 7.83e-05;

        private const double MaxHpGrowth = 8.116200578592093;
        private const double ArmorGrowth = 8.120227038183694;

        /// <summary>The doll's base stat at level 60, derived from its level-1 stat.</summary>
        /// <param name="attributeId">1 Pow, 2 MaxHp, 4 ShieldArmor.</param>
        /// <param name="level1Stat">The doll's level-1 value for that attribute.</param>
        /// <param name="growthTier">Field 7 of the doll's property row; only Pow uses it.</param>
        public static double AtAnchorLevel(int attributeId, ulong level1Stat, ulong growthTier)
        {
            double growth = attributeId switch
            {
                1 => PowGrowthBase + (PowGrowthPerTier * growthTier),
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
