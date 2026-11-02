using System.Collections.Generic;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// A doll's own base stat block — the numbers the client prints in "Unit Information".
    /// </summary>
    /// <remarks>
    /// <para>
    /// These are <b>data</b>, not a derived value. The game computes them on the client from inputs the server already
    /// sends, and **no table in the build carries them**: a full scan of all 1,572 tables finds no row containing
    /// Groza's 539 / 1981 / 553 together, and her level-1 row (62 / 244 / 68) times the level curve is 431 / 1696 /
    /// 473 — 3× and 2 different factors away. The ratio is not even constant per stat (8.6935 / 8.1189 / 8.1324), so
    /// one multiplier cannot produce them either.
    /// </para>
    /// <para>
    /// The operator's DPS simulator resolves this the same way: it stores each doll's max-level base as declared data
    /// (`base: { atk: 748, hp: 1819, def: 569 }` for Vector) because no source formula reproduces it.
    /// </para>
    /// <para>
    /// Entries are level-60 anchors. A doll not listed falls back to `level-1 base × level curve`, which is the
    /// previous behaviour and is correct at low level.
    /// </para>
    /// </remarks>
    internal static class GunBaseStats
    {
        /// <summary>The level they were read at — every anchor is a max-level unit-information block.</summary>
        public const int AnchorLevel = 60;

        /// <summary>Doll id → (Pow, MaxHp, ShieldArmor) at <see cref="AnchorLevel"/>.</summary>
        private static readonly Dictionary<uint, (ulong Pow, ulong MaxHp, ulong Armor)> Anchors = new()
        {
            // Read from the in-game "Unit Information" panel, class Bulwark, stability 12, movement 6.
            [1017] = (539, 1981, 553),
        };

        /// <summary>
        /// The doll's own base block at the anchor level, or <c>null</c> when the doll has no recorded anchor.
        /// </summary>
        public static (ulong Pow, ulong MaxHp, ulong Armor)? AtAnchor(uint gunId) =>
            Anchors.TryGetValue(gunId, out (ulong Pow, ulong MaxHp, ulong Armor) anchor) ? anchor : null;

        /// <summary>Doll id → Remoulding Pattern flat (Pow, MaxHp, ShieldArmor) at <see cref="AnchorLevel"/>.</summary>
        /// <remarks>
        /// The pattern's contribution is <b>also</b> client-computed and absent from the tables: `RemouldPluginUids` is
        /// empty for every doll here yet the panel still prints a pattern line, so it derives from `RemouldIdx` (60)
        /// alone. No table carries a row with both 231 and 616 in it — the same negative result as the base block.
        /// Values read from the refitting room's "Remolding Pattern" line.
        /// </remarks>
        private static readonly Dictionary<uint, (ulong Pow, ulong MaxHp, ulong Armor)> Patterns = new()
        {
            [1017] = (231, 616, 231),
        };

        /// <summary>The doll's Remoulding Pattern flats, or <c>null</c> when not recorded.</summary>
        public static (ulong Pow, ulong MaxHp, ulong Armor)? PatternAtAnchor(uint gunId) =>
            Patterns.TryGetValue(gunId, out (ulong Pow, ulong MaxHp, ulong Armor) pattern) ? pattern : null;
    }
}
