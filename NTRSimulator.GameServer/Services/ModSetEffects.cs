using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;

namespace NTRSimulator.GameServer.Services;

/// <summary>
/// Attachment **set effects** — the battle buff a completed set hands its wearer.
/// </summary>
/// <remarks>
/// <para>
/// **Measured, not derived.** Retail's record carries the completed set as a battle-buff entry in the unit's skills block
/// (`f11.f15 = {f1 buff, f2 value, f3 0}`), and the client applies exactly what it is given: it does **not** compute set
/// effects itself (P449 — a 3-piece set on a Burn doll changed nothing until the buff was sent). The value below comes
/// from a retail capture of the same doll, same weapon, with and without the set:
/// `tools/captures/sharkry-set.pcap` (P450).
/// </para>
/// <para>
/// **Known sets.** `531` at 3 pieces → buff `1011`, value `500`. Sending it to our own client lifted Sharkry's Burn
/// skill from 604 to 723 (+19.7 %), which is the set's advertised +20 %. Other sets are **not** in this table because
/// their ids have never been observed; the mapping lives in no client table we can read (P449 searched for it). An
/// unmapped set is logged and sends nothing — a silent wrong buff is worse than an absent one.
/// </para>
/// <para>
/// The set identity is `WeaponModData.AffixPlanId` (the table field previously called "set"), and a piece counts once per
/// worn attachment whose definition carries that plan.
/// </para>
/// </remarks>
public static class ModSetEffects
{
    /// <summary>(affix plan, pieces) → (battle buff id, buff value).</summary>
    private static readonly Dictionary<(uint AffixPlan, int Pieces), (ulong Buff, ulong Value)> Known = new()
    {
        [(531u, 3)] = (1011UL, 500UL),
    };

    /// <summary>
    /// The buff a doll's worn attachments complete, or <c>null</c> when no known set is satisfied.
    /// </summary>
    public static (uint AffixPlan, int Pieces, ulong Buff, ulong Value)? Resolve(
        ITableService tables, IEnumerable<WeaponModEntity> worn)
    {
        Dictionary<uint, WeaponModData> definitions = tables.GetTable<WeaponModData>()
            .ToDictionary(row => row.Id);

        Dictionary<uint, int> counts = [];

        foreach (WeaponModEntity mod in worn)
        {
            if (!definitions.TryGetValue(mod.WeaponModId, out WeaponModData? row)) continue;
            if (row.AffixPlanId == 0) continue;

            counts[row.AffixPlanId] = counts.GetValueOrDefault(row.AffixPlanId) + 1;
        }

        foreach ((uint affixPlan, int pieces) in counts.OrderByDescending(pair => pair.Value))
        {
            if (Known.TryGetValue((affixPlan, pieces), out (ulong Buff, ulong Value) entry))
                return (affixPlan, pieces, entry.Buff, entry.Value);
        }

        return null;
    }
}
