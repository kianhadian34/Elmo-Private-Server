using NTRSimulator.Common.Table;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// Rolls an attachment's **calibration vector** — `suit` (`GunWeaponMod.f7`), the three orange bars on the
    /// attachment panel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Decoded from `tools/captures/steam3.0-calibration-polarization.pcap`: the Calibrate button sends
    /// `CS_GunWeaponModPolarization` (11073) with `{ id, items: {8307: n} }` and the server answers
    /// `SC_GunWeaponModPolarization` (11074) with the re-rolled mod. Two calibrations of the same bipod in that
    /// capture produced `[700, 900, 700]` and `[200, 1700, 800]` — three values in the same space as
    /// <c>PolarityAffixData</c>'s keys, packed `crit | attack &lt;&lt; 16 | boost &lt;&lt; 32` (tenths of a percent, so
    /// 700 = 7.0%). The panel in the same capture read +90 attack / +70 crit / +70 boost for the first of them.
    /// </para>
    /// <para>
    /// The affix group (<c>WeaponModData.PolarityAffix</c> → <c>PolarityAffixData</c>) is what makes a definition
    /// calibratable at all; its own weights are **not** used for the numbers any more. Retail rolls the whole
    /// 10 %–200 % table, which the operator found miserable — most rolls landed at 10 %–90 %, i.e. barely above the
    /// base stat. Calibration now draws uniformly from **100 % to 200 %** (<see cref="MinPercent"/> /
    /// <see cref="MaxPercent"/>), in the same 10 % steps the retail values use (700 = 70 % → 100 % = 1000,
    /// 200 % = 2000). Every calibration is therefore a real upgrade.
    /// </para>
    /// <para>
    /// If a definition has no affix group or the group has no row, the caller must leave the vector untouched
    /// rather than write a random number into the stat block.
    /// </para>
    /// </remarks>
    public static class AttachmentCalibration
    {
        /// <summary>Lowest affix value a calibration may roll, in percent (100 % = the stat doubles).</summary>
        public const uint MinPercent = 100;

        /// <summary>Highest affix value a calibration may roll, in percent.</summary>
        public const uint MaxPercent = 200;

        /// <summary>The vector stores tenths of the printed percent (700 = 70 %), so one percent is ten units.</summary>
        private const uint UnitsPerPercent = 10;

        /// <summary>Retail's values are multiples of 100, i.e. 10 % steps; keep the same grid.</summary>
        private const uint GridStep = 100;

        /// <summary>The packed vector for one calibration, or <c>null</c> when the tables cannot describe it.</summary>
        public static ulong? Roll(ITableService tables, uint stcId)
        {
            WeaponModData? definition = tables.GetTable<WeaponModData>().FirstOrDefault(row => row.Id == stcId);
            if (definition is null) return null;

            uint group = definition.PolarityAffix;
            if (group == 0) return null;

            PolarityAffixData? affixes = tables.GetTable<PolarityAffixData>()
                .FirstOrDefault(row => row.PolarityAffix == group);
            if (affixes is null) return null;

            // The group's row still gates calibratability; its weights no longer pick the numbers (see the class
            // remarks — the operator asked for a 100 %..200 % floor so every roll is an upgrade).
            if (Parse(affixes.PolarityValue).Count == 0) return null;

            // Packing lives in `AttachmentRolls` — it reproduces both retail vectors exactly
            // (`PackSuit(700, 900, 700) == 3006536090300`), so there is one definition of the word order.
            return AttachmentRolls.PackSuit(DrawWithinRange(), DrawWithinRange(), DrawWithinRange());
        }

        /// <summary>
        /// The maximum vector: every affix at <see cref="MaxPercent"/>. **Extreme Calibration** hands this out instead
        /// of a roll — the operator's rule is that a Targeting Calibration Chip maxes the attachment with no RNG
        /// (P368).
        /// </summary>
        public static ulong MaxVector() => AttachmentRolls.PackSuit(
            MaxPercent * UnitsPerPercent, MaxPercent * UnitsPerPercent, MaxPercent * UnitsPerPercent);

        /// <summary>
        /// Percentage points one Targeting Calibration Chip adds. The operator's screenshot pins it: 110 % + 9 chips
        /// → 200 % and 130 % + 8 chips → 200 %, i.e. a 10 % step with a 200 % ceiling (P368).
        /// </summary>
        public const uint ChipStepPoints = 10;

        /// <summary>
        /// Adds <paramref name="points"/> percentage points to one slot of a vector, clamped at
        /// <see cref="MaxPercent"/> — one Targeting Calibration Chip's worth of progress (P368).
        /// </summary>
        /// <param name="suit">The packed vector.</param>
        /// <param name="slot">0 = crit, 1 = attack (the defence bar), 2 = boost (health).</param>
        /// <param name="points">Percentage points to add, e.g. 10 for one chip.</param>
        public static ulong AddPoints(ulong suit, int slot, uint points)
        {
            (uint crit, uint attack, uint boost, uint fourth) = AttachmentRolls.UnpackSuit(suit);

            uint ceiling = MaxPercent * UnitsPerPercent;

            switch (slot)
            {
                case 0: crit = Math.Min(ceiling, crit + points * UnitsPerPercent); break;
                case 1: attack = Math.Min(ceiling, attack + points * UnitsPerPercent); break;
                case 2: boost = Math.Min(ceiling, boost + points * UnitsPerPercent); break;
            }

            return AttachmentRolls.PackSuit(crit, attack, boost);
        }

        /// <summary>One affix value, uniform over the inclusive 100 %–200 % grid.</summary>
        private static uint DrawWithinRange()
        {
            uint lowest = MinPercent * UnitsPerPercent;
            uint highest = MaxPercent * UnitsPerPercent;

            int steps = (int)((highest - lowest) / GridStep) + 1;

            return lowest + (uint)Random.Shared.Next(steps) * GridStep;
        }

        /// <summary>`"100:1:1,200:2:2,…"` → (value, weight) pairs. The third number (rank) is not used here.</summary>
        private static List<(uint Value, int Weight)> Parse(string column)
        {
            List<(uint, int)> entries = [];

            foreach (string chunk in column.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = chunk.TrimEnd(';').Split(':');
                if (parts.Length < 2) continue;
                if (!uint.TryParse(parts[0], out uint value)) continue;
                if (!int.TryParse(parts[1], out int weight) || weight <= 0) continue;

                entries.Add((value, weight));
            }

            return entries;
        }

    }
}
