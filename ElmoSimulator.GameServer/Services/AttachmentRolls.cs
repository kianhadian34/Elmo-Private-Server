using System.Text.Json;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Rolls the instance half of a dropped attachment: the base stat roll, and nothing else (P338).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A `GunWeaponMod` is a definition (`stc_id`) plus instance data, and two of those fields carry stats. Both were
    /// decoded from retail captures rather than guessed:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// `locked` (f3) is the **base stat roll**, not a lock flag: four `uint16` little-endian words, each
    /// `statId * 100 + roll%`. That is why two copies of one attachment show different stock magnitudes with the same
    /// cap. A random 64-bit value here makes the client render **no stat block and no set badge** (measured, P337).
    /// </description></item>
    /// <item><description>
    /// `suit` (f7) is the **calibration** vector — `crit | attack&lt;&lt;16 | boost&lt;&lt;32` in tenths of a percent, applied
    /// as `base x (1 + pct)`. Decoded from a retail capture where one bipod was calibrated twice: `[700,900,700]` and
    /// `[200,1700,800]`, matching the panel's +90/+70/+70 and +170/+20/+80 exactly.
    /// </description></item>
    /// </list>
    /// </remarks>
    public static class AttachmentRolls
    {
        public sealed record Roll(ulong Suit, uint Power, uint Exp, ulong Locked);

        /// <summary>
        /// A stock roll for one definition: no calibration vector, a real base stat roll, and the **selected** suit
        /// power (P339).
        /// </summary>
        /// <remarks>
        /// <para>
        /// A **drop is always stock**. The orange fill on the attachment bars is the calibration path and only exists
        /// once the player calibrates, so `suit` is 0 here; calibration is a separate player action (polarization),
        /// never something the result screen hands out (P338).
        /// </para>
        /// <para>
        /// `powerId` is the account's preparation-dialog choice resolved through `SuitPlanPowers` — not a random value.
        /// It was `Random.Shared.Next(1, 17)` until P339, which gave every dropped attachment an arbitrary effect that
        /// disagreed with the dialog. A power of 0 (no selection, or an unmapped plan) falls back explicitly rather
        /// than silently drawing one.
        /// </para>
        /// </remarks>
        public static Roll Next(uint stc, uint powerId) =>
            new(0, powerId == 0 ? SuitPlanPowers.FallbackPower : powerId, UnlockedExp, GenerateRoll(stc));

        /// <summary>
        /// `exp` (f6) is the attachment's **lock state**, not experience: this server rendered every attachment locked
        /// while it granted `1` and none after it granted `2`, whatever the plan or the switch said (P347c), and retail's
        /// own account splits 418 × `1` / 594 × `2` — some pieces locked, most not.
        /// </summary>
        public const uint LockedExp = 1;

        /// <summary>`exp` for an attachment the plan does not match, or when auto-lock is off.</summary>
        public const uint UnlockedExp = 2;

        /// <summary>
        /// Generates a fresh stat roll for `stc` instead of replaying one retail shipped (P348).
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Why not sample `base-rolls.json`.** That file is a census of retail's *surviving* attachments, so it carries
        /// survivor bias: Attack + Attack Boost + Crit Rate (ids 1, 9, 29) is **270 of 1,097 sampled rolls = 24.6 %**, and
        /// on the operator's own account **84 of 160 attachments (52 %)**. Sampling it reproduced the bias exactly, which
        /// reads as broken RNG — the operator reported it, twice, before it was measured.
        /// </para>
        /// <para>
        /// **What is kept.** Only *legality*, measured from the same census: the attributes a definition has ever shown
        /// (each of the 42 pool definitions shows between 3 and 8 of the 8 known attribute ids) and, per attribute, the
        /// observed value range. Everything inside that space is drawn uniformly.
        /// </para>
        /// <para>
        /// **Distribution.** Three attributes 75 % of the time and four 25 %, matching retail's 793 three-attribute and
        /// 295 four-attribute rolls; the attributes are drawn without replacement from the definition's own set and the
        /// slot order is shuffled; each value is uniform inside its attribute's range. Simulated over the 42 pool
        /// definitions this puts (1, 9, 29) at **12.7 %** instead of 24.6 %, with no combo above ~13 %.
        /// </para>
        /// <para>
        /// A definition with no census entry falls back to a sampled roll, which is still valid — only the mix is biased.
        /// </para>
        /// </remarks>
        public static ulong GenerateRoll(uint stc)
        {
            BaseRolls rolls = Rolls.Value;

            if (!rolls.AttributesByDefinition.TryGetValue(stc, out uint[]? allowed) || allowed.Length == 0)
                return rolls.All.Length > 0 ? rolls.All[Random.Shared.Next(rolls.All.Length)] : 32_049_064_118_573UL;

            // **How many** attributes a definition rolls is fixed per definition, not random (P349). Across the
            // census, 114 definitions always carry 3 attributes, 43 always 4 and 8 always 2 — not one definition
            // mixes counts. In the Target Study pool that is exact by slot: slot 53 (set 531) → 3, slot 54 (set
            // 541) → 4. A global split here is what produced "some muzzles with three stats".
            int count = rolls.CountByDefinition.TryGetValue(stc, out int fixedCount) && fixedCount > 0
                ? Math.Min(fixedCount, allowed.Length)
                : Math.Min(Random.Shared.NextDouble() < FourAttributeChance ? 4 : 3, allowed.Length);

            // Draw without replacement: copy the definition's set and pick from it, so a roll never repeats an attribute.
            uint[] pool = [.. allowed];
            for (int i = 0; i < count; i++)
            {
                int pick = Random.Shared.Next(i, pool.Length);
                (pool[i], pool[pick]) = (pool[pick], pool[i]);
            }

            ulong roll = 0;
            for (int slot = 0; slot < count; slot++)
            {
                uint attribute = pool[slot];
                (byte min, byte max) = rolls.ValueRanges.TryGetValue(attribute, out (byte, byte) range) ? range : ((byte)1, (byte)50);
                ushort word = (ushort)((attribute << 8) | (ushort)Random.Shared.Next(min, max + 1));
                roll |= (ulong)word << (16 * slot);
            }

            return roll;
        }

        /// <summary>
        /// The roll range retail has ever shown for one attribute, taken from the census in `base-rolls.json`. The
        /// **maximum is the line the calibration screen draws under each stat** — Extreme Calibration fills the base
        /// stat up to it first (P368).
        /// </summary>
        public static (byte Min, byte Max) RangeOf(uint attribute)
        {
            return Rolls.Value.ValueRanges.TryGetValue(attribute, out (byte Min, byte Max) range)
                ? range
                : ((byte)0, (byte)0);
        }

        /// <summary>Share of retail's rolls that carry four attributes: 295 of 1,088 three-or-four rolls.</summary>
        private const double FourAttributeChance = 0.27;

        /// <summary>The attribute ids a roll carries, sorted, as `1,9,29` — for logs and the per-clear mix summary.</summary>
        public static string Describe(ulong roll)
        {
            List<uint> attributes = [];
            for (int slot = 0; slot < 4; slot++)
            {
                ushort word = (ushort)((roll >> (16 * slot)) & 0xFFFF);
                if (word != 0) attributes.Add((uint)(word >> 8));
            }

            attributes.Sort();
            return string.Join(",", attributes);
        }

        /// <summary>
        /// Packs a calibration vector (tenths of a percent) into the client's `suit` layout: **one multiplier per
        /// base-roll word, in the same slot**.
        /// </summary>
        /// <remarks>
        /// The words are positional, not family-typed. Retail's captured bipod
        /// (`tools/captures/steam3.0-calibration-polarization.pcap`) is a three-attribute definition — base roll
        /// `0x1D26_0115_092D` = Attack Boost 45 / Attack 21 / Crit Rate 38 — and its two vectors are
        /// `0x0000_02BC_0384_02BC` (70 / 90 / 70 %) and `0x0000_0320_06A4_00C8` (20 / 170 / 80 %): three attributes,
        /// three multipliers, the fourth word zero, and the **base roll unchanged**. A four-attribute definition
        /// (every slot-54 muzzle) therefore needs all four words; writing three leaves its last stat at its base
        /// value — the operator's "a muzzle only gains 3 stats" report (P369).
        /// </remarks>
        public static ulong PackSuit(uint word0, uint word1, uint word2, uint word3 = 0) =>
            word0 | ((ulong)word1 << 16) | ((ulong)word2 << 32) | ((ulong)word3 << 48);

        /// <summary>Number of populated (non-zero) words in a base roll or a vector, 0–4.</summary>
        public static int WordCount(ulong roll)
        {
            int count = 0;
            for (int slot = 0; slot < 4; slot++)
                if (((roll >> (16 * slot)) & 0xFFFF) != 0) count++;
            return count;
        }

        /// <summary>Splits a `suit` value into its four 16-bit words (tenths of a percent). Used by logs and tests.</summary>
        public static (uint Word0, uint Word1, uint Word2, uint Word3) UnpackSuit(ulong suit) =>
            ((uint)(suit & 0xFFFF), (uint)((suit >> 16) & 0xFFFF), (uint)((suit >> 32) & 0xFFFF), (uint)(suit >> 48));

        private sealed record BaseRolls(
            Dictionary<uint, ulong[]> ByDefinition,
            ulong[] All,
            Dictionary<uint, uint[]> AttributesByDefinition,
            Dictionary<uint, (byte Min, byte Max)> ValueRanges,
            Dictionary<uint, int> CountByDefinition);

        private static readonly Lazy<BaseRolls> Rolls = new(LoadBaseRolls);

        private static BaseRolls LoadBaseRolls()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "base-rolls.json");
            try
            {
                if (!File.Exists(path))
                    return new BaseRolls([], [], [], [], []);

                JsonSerializerOptions options = new() { PropertyNameCaseInsensitive = true };
                BaseRollDocument document = JsonSerializer.Deserialize<BaseRollDocument>(File.ReadAllText(path), options)!;

                Dictionary<uint, ulong[]> byDefinition = [];
                foreach ((string key, ulong[] values) in document.ByDefinition)
                    if (uint.TryParse(key, out uint stc)) byDefinition[stc] = values;

                // What the census is used for now: only the *legal space* — which attributes a definition has ever
                // shown, and the value range each attribute has ever taken. The rolls themselves are generated (P348).
                Dictionary<uint, uint[]> attributes = [];
                Dictionary<uint, (byte Min, byte Max)> ranges = [];
                Dictionary<uint, int> counts = [];

                foreach ((uint stc, ulong[] values) in byDefinition)
                {
                    HashSet<uint> seen = [];
                    foreach (ulong roll in values)
                        for (int slot = 0; slot < 4; slot++)
                        {
                            ushort word = (ushort)((roll >> (16 * slot)) & 0xFFFF);
                            if (word == 0) continue;

                            uint attribute = (uint)(word >> 8);
                            byte value = (byte)(word & 0xFF);
                            seen.Add(attribute);

                            if (ranges.TryGetValue(attribute, out (byte Min, byte Max) range))
                                ranges[attribute] = (Math.Min(range.Min, value), Math.Max(range.Max, value));
                            else
                                ranges[attribute] = (value, value);
                        }

                    if (seen.Count == 0) continue;

                    attributes[stc] = [.. seen];

                    // The count is a property of the definition: every roll of it carries the same number.
                    counts[stc] = values.Length > 0
                        ? Enumerable.Range(0, 4).Sum(slot => ((values[0] >> (16 * slot)) & 0xFFFF) != 0 ? 1 : 0)
                        : 0;
                }

                string countMix = string.Join("/", counts.Values.GroupBy(c => c).OrderBy(g => g.Key)
                    .Select(g => $"{g.Count()}x{g.Key}"));

                Log.Information(
                    "AttachmentRolls: {Defs} definition(s) censused, {Attrs} attribute id(s) with ranges, counts {Mix} — rolls are generated, not sampled (P348/P349)",
                    attributes.Count, ranges.Count, countMix);

                return new BaseRolls(byDefinition, document.All, attributes, ranges, counts);
            }
            catch (Exception ex) { Log.Error(ex, "AttachmentRolls: could not read {Path}", path); return new BaseRolls([], [], [], [], []); }
        }

        private sealed record BaseRollDocument(string Source, string Note, Dictionary<string, ulong[]> ByDefinition, ulong[] All);
    }
}
