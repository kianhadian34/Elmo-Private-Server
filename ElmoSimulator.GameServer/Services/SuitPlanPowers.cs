using System.Collections.Concurrent;
using System.Text.Json;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// The Target Study preparation dialog's suit-plan selection, and the power id it maps to (P339).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client sends the choice in <c>CS_SimCombatWeaponModAssignedDrop.HDABMJHKFIE</c> (20066, **field 3**) as a
    /// **suit plan id** — not a set id, which is what the pre-P339 notes asserted. The mapping is the client's own
    /// table, `ModPowerBySuitPlanIdData` (18 rows, `f1` = plan, `f2` = power id), and the power is what a
    /// `GunWeaponMod` carries in `mod_suit_power_id` (field 4).
    /// </para>
    /// <para>
    /// Measured in game: plan <c>109</c> → power <c>8</c> → `WeaponPart_ModPower_Fire` (the effect the UI calls
    /// "Burn Boost"), and plan <c>104</c> → power <c>3</c> → `WeaponPart_ModPower_Critical01`. Set ids (`531`, `541`)
    /// belong to the *definitions* in a stage's drop package and are not a function of this selector, so nothing here
    /// filters the pool.
    /// </para>
    /// <para>
    /// The selection is held per account **in memory**: the client sends 20066 immediately before it confirms the
    /// raid (measured — `p339-server.log`, 20066 then `CS_Raid` in the same second), so a same-session value is
    /// sufficient for the drops to honour it. Persisting it across a restart needs an account column and is
    /// deliberately not done here.
    /// </para>
    /// </remarks>
    public static class SuitPlanPowers
    {
        /// <summary>
        /// Power used when the account has made no selection this session, or selected a plan this table does not
        /// contain: 8 = plan 109 = `WeaponPart_ModPower_Fire`, the only selection ever observed in game.
        /// </summary>
        public const uint FallbackPower = 8;

        internal sealed record Plan(uint[] Powers, string?[] Effects);

        private static readonly ConcurrentDictionary<uint, uint> Selection = new();

        private static readonly Lazy<Dictionary<uint, Plan>> Plans = new(Load);

        /// <summary>Records the account's chosen suit plan. A zero/absent field is ignored, not treated as a choice.</summary>
        public static void Select(uint uid, uint planId)
        {
            if (planId == 0) return;
            Selection[uid] = planId;
        }

        /// <summary>The plan this account chose this session, or 0 when it has not chosen one.</summary>
        public static uint SelectedPlan(uint uid) => Selection.TryGetValue(uid, out uint plan) ? plan : 0;

        /// <summary>
        /// The power ids a plan maps to, or an empty array when the plan is not in the table. Empty is the honest
        /// answer for an unknown plan — the caller decides what to do, and logs it.
        /// </summary>
        public static uint[] PowersFor(uint planId) =>
            Plans.Value.TryGetValue(planId, out Plan? plan) ? plan.Powers : [];

        /// <summary>The effect name behind a power id, for logs only (`WeaponPart_ModPower_Fire`); null if unnamed.</summary>
        public static string? EffectFor(uint powerId)
        {
            foreach (Plan plan in Plans.Value.Values)
                for (int i = 0; i < plan.Powers.Length; i++)
                    if (plan.Powers[i] == powerId) return plan.Effects[i];

            return null;
        }

        /// <summary>
        /// The power id a drop from this account should carry: the mapped power of the selected plan, else
        /// <see cref="FallbackPower"/>. Logged at Information so a run always states which selector was applied.
        /// </summary>
        public static uint EffectivePower(uint uid)
        {
            uint planId = SelectedPlan(uid);
            if (planId == 0)
            {
                Log.Information("SuitPlan: uid {Uid} has no selection this session -> power {Power} (fallback)",
                    uid, FallbackPower);
                return FallbackPower;
            }

            uint[] powers = PowersFor(planId);
            if (powers.Length == 0)
            {
                Log.Warning("SuitPlan: uid {Uid} selected plan {Plan}, which is not in suit-plans.json -> power {Power} (fallback)",
                    uid, planId, FallbackPower);
                return FallbackPower;
            }

            // One plan in the table maps to several powers; a dropped attachment carries one of them.
            uint power = powers[Random.Shared.Next(powers.Length)];
            Log.Information("SuitPlan: uid {Uid} plan {Plan} -> power {Power} ({Effect})",
                uid, planId, power, EffectFor(power) ?? "unnamed");
            return power;
        }

        private static Dictionary<uint, Plan> Load()
        {
            Dictionary<uint, Plan> plans = [];

            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Data", "suit-plans.json");
                if (!File.Exists(path))
                {
                    Log.Warning("SuitPlanPowers: {Path} is missing; every drop will carry power {Power}",
                        path, FallbackPower);
                    return plans;
                }

                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (JsonProperty entry in doc.RootElement.GetProperty("plans").EnumerateObject())
                {
                    if (!uint.TryParse(entry.Name, out uint planId)) continue;

                    uint[] powers = [.. entry.Value.GetProperty("powers").EnumerateArray().Select(p => p.GetUInt32())];
                    string?[] effects = [.. entry.Value.GetProperty("effects").EnumerateArray()
                        .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null)];

                    if (powers.Length > 0) plans[planId] = new Plan(powers, effects);
                }

                Log.Information("SuitPlanPowers: {Count} suit plan(s) loaded", plans.Count);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "SuitPlanPowers: could not read suit-plans.json; every drop will carry power {Power}",
                    FallbackPower);
            }

            return plans;
        }
    }
}
