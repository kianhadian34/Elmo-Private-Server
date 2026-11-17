using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.GameServer.Services;

/// <summary>
/// Attachment **set effects** — the battle buff a completed set hands its wearer.
/// </summary>
/// <remarks>
/// <para>
/// **The set is a property of the instance, not of the definition.** Each attachment row carries a *suit power id*
/// (`WeaponMods.Field5`, sent to the client as `GunWeaponMod.mod_suit_power_id`), and that id **is** the set: a completed
/// set is simply enough worn pieces sharing one power id. Two tables answer the rest — `ModPowerBySuitPlanIdData`
/// (18 rows, `suit_plan_id → repeated power`, plans `102…117` → powers `1…16`) and `ModPowerEffectData` (16 rows,
/// `power_skill` = `map<pieces, skill>`, `name` = the set's display text). Every row in this build is `{3: skill}`: one
/// three-piece tier per set.
/// </para>
/// <para>
/// **Measured, not inferred.** The four committed `10307` fixtures carry `f9.f4` exactly on the slots whose definition is
/// the sights group, and its value is the set — `7` (Physical Boost) on doll `1009`, `8` (Burn) on `1042`, `11`
/// (Electric) on `1013` and `1056`, `12` (Hydro) on `1035` — while the muzzle slot (plan `541`) omits the field on all
/// eleven captured units. The `f15` entry in the same records carries the matching skill (`{1: 1011, …}` for Burn), and
/// our own client applied it: Sharkry's Burn skill 604 → 723.
/// </para>
/// <para>
/// **What this replaced (P454).** P451 keyed the set on `WeaponModData.AffixPlanId` and hardcoded `531 ×3 → 1011`. That
/// plan is the *definition's slot group*: every sight in the game carries `531`, whatever element it belongs to, so the
/// mapping was only ever right by coincidence — every attachment this server dropped had power `8`, and `8` is Burn. The
/// moment a second set is worn, that key reports the wrong set or none. The power id is the same value the client shows
/// and the same value the record carries, so it is the only key that can be right for all sixteen sets.
/// </para>
/// </remarks>
public static class ModSetEffects
{
    /// <summary>A completed set: the power it belongs to, the pieces required, and the battle buff it grants.</summary>
    /// <param name="Power">`WeaponMods.Field5` — the suit power id (1…16 in this build).</param>
    /// <param name="Pieces">The piece count the buff was taken at.</param>
    /// <param name="Buff">The id to send in `f11.f15.f1`.</param>
    public readonly record struct Resolved(uint Power, int Pieces, ulong Buff);

    /// <summary>The buff value retail carries in `f11.f15.f2` — constant across every captured set.</summary>
    public const ulong BuffValue = 500;

    /// <summary>
    /// Whether a piece's definition can carry a set at all.
    /// </summary>
    /// <remarks>
    /// **Secondary slots never carry a set — no exception.** Retail's slot 54 (the muzzles) has the power field absent on
    /// 292 of 292, and slot 44 on 4 of 4 (P350); the primary slot of each pair spans the whole 1–16 range. The slot is
    /// `WeaponModData.f15` (`polarity_affix`); an odd slot keeps the effect, an even one never has it, and an unknown
    /// definition is left alone rather than silently stripped.
    /// </remarks>
    public static bool CarriesSet(ITableService tables, uint weaponModId)
    {
        uint slot = SlotOf(tables, weaponModId);
        return slot == 0 || slot % 2 == 1;
    }

    /// <summary>The definition's slot (`WeaponModData.f15`), or 0 when it is not in the table.</summary>
    public static uint SlotOf(ITableService tables, uint weaponModId) => (uint)(
        tables.GetTable<WeaponModData>()
              .FirstOrDefault(row => row.Id == weaponModId)?.PolarityAffix ?? 0);

    /// <summary>
    /// The set a doll's worn attachments complete, or <c>null</c> when no set is satisfied.
    /// </summary>
    /// <remarks>
    /// Pieces with power <c>0</c> are skipped: retail gives a family's secondary slot (the muzzles) no set effect at all,
    /// and its recorded slot omits the field. A power with no `ModPowerEffectData` row is skipped as well and the caller
    /// logs it — a wrong buff is worse than an absent one.
    /// </remarks>
    public static Resolved? Resolve(ITableService tables, IEnumerable<WeaponModEntity> worn)
    {
        Dictionary<uint, ModPowerEffectData> effects = tables.GetTable<ModPowerEffectData>()
            .ToDictionary(row => row.Id);

        Dictionary<uint, int> counts = [];

        foreach (WeaponModEntity mod in worn)
        {
            if (mod.Field5 == 0) continue;

            // P464: a muzzle never completes a set, whatever its row says. Three legacy rows in this account carry a power
            // stamped before P350 taught the drop path otherwise; without this guard two sights plus one of those muzzles
            // would report a complete three-piece set that retail cannot have.
            if (!CarriesSet(tables, mod.WeaponModId)) continue;

            counts[mod.Field5] = counts.GetValueOrDefault(mod.Field5) + 1;
        }

        // Largest group first: a doll can wear pieces of more than one set, and the one she has most of is the one that
        // would complete first. Ties fall back to the lowest power id so the result is deterministic.
        foreach ((uint power, int pieces) in counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key))
        {
            if (!effects.TryGetValue(power, out ModPowerEffectData? effect)) continue;

            foreach ((uint required, uint skill) in effect.PowerSkill.OrderBy(pair => pair.Key))
            {
                if (pieces >= required && skill != 0) return new Resolved(power, (int)required, skill);
            }
        }

        return null;
    }
}
