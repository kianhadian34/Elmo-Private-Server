using System;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// The parts of a doll's base stat block that are not stored per doll.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The base block itself is now derived from the game's own tables — see <c>StageHandler.ExpansionFlats</c> and
    /// <c>StageHandler.LevelFactor</c>:
    /// </para>
    /// <code>
    /// base = ceil(level-1 stat × curve(level) + Σ Neural Expansion grants)
    /// </code>
    /// <para>
    /// Until P423 this class carried three fitted growth constants that absorbed the expansion grants into a per-doll
    /// multiplier. They reproduced level-60 dolls and nothing else: Faye's level-1 panel is exactly her table row and
    /// her level-20 panel is exactly <c>row × 2.15</c>, while a level-60 factor at those levels overshoots by 26 %.
    /// Those constants are gone — do not reintroduce them. The operator's own diagnosis was the missing piece: Neural
    /// Expansion grants stats as well as raising the level cap, and it is a table lookup, not a curve fit.
    /// </para>
    /// <para>
    /// What remains here is the Remoulding Pattern's flat, which genuinely is client-computed: a scan of all 1,580
    /// tables for a row containing <c>231 ∧ 616</c> returns nothing.
    /// </para>
    /// </remarks>
    internal static class GunBaseStats
    {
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
