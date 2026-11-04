using NTRSimulator.Common.Table;

namespace NTRSimulator.GameServer.Services;

/// <summary>
/// The weapon-derived ids a camp unit carries in its skills block (`f11`): the armament/trait skill, the imprint
/// skill and the weapon's effect skill. All three are table lookups on the weapon the doll is wearing.
/// </summary>
/// <remarks>
/// <para>
/// **Measured, not derived.** Retail's record was decoded from the four committed `SC_StageInto` fixtures
/// (`tools/captures/golden/msg_10307_*.bin`, 11 units across four captures) and every skills-block field resolves to
/// a row we already own:
/// </para>
/// <list type="table">
/// <item><term>`f9` — trait / armament</term><description>`WeaponBreakData[weapon, break_num].skill`.
/// **11 of 11** retail units exact, including the one whose weapon sat at break 6: her record carried the rank-6
/// variant (`5104036`, "+30 %") where the table's break-1 row is `5104031` ("+15 %"). That is what proves the
/// field is the *break-levelled* skill and not the weapon's base.</description></item>
/// <item><term>`f16` — effect</term><description>`BattleWeaponData[weapon].IADBOPNDJMN` (a repeated field, one entry
/// on every weapon that has one). Present on **4 of 4** level-60 captured units whose weapon declares an effect, and
/// **absent on 7 of 7** whose weapon declares none — the field is conditional, and retail omits it rather than
/// sending zero.</description></item>
/// <item><term>`f13` — imprint</term><description>`BattleWeaponData[weapon].IHDKEPFCNJB`, but **only when the weapon
/// is that doll's own**: a signature weapon is `dollId*10 + 3`, and every one of the **50** such weapons in the table
/// carries an imprint while the **7** non-signature weapons that carry one are the cross-doll `110xx` family. Retail
/// sends `f13` on **3 of 3** captured units wearing their own weapon, and omits it on **2 of 2** wearing someone
/// else's (`1013` with `10403`, Sharkry `1022` with `11038` → "Imprint Skill – Tololo").</description></item>
/// </list>
/// <para>
/// **Why it matters.** Before this the block sent a hardcoded `f9 = 5110091` — literally "Fire Armament: damage
/// +1 %" — for every doll, and no `f16` at all. The id that names a weapon's trait therefore never reached the
/// client: Faye's `Vestal Suspire` (`5104331`, "Physical damage +10 %, and +10 % within 3 tiles") was rendered in the
/// refitting room from client-side data and **never applied in battle** (P437/P438 measured 1135 damage at both
/// ranges), because the battle's copy of that skill is the one this record has to carry.
/// </para>
/// <para>
/// The id strings are the client's own words: `BattleSkillDisplayData` names each skill through
/// `BattleSkillData`'s display rows, which resolve in `LangPackageTableEnusData` — e.g. `5110091` → "Fire
/// Armament / Increase damage by 1 %", `5104331` → "Vestal Suspire / Physical damage is increased by 10 %…".
/// </para>
/// </remarks>
public static class WeaponBattleSkills
{
    /// <summary>The three skills a weapon contributes, in record-field order. Zero means "not sent".</summary>
    /// <param name="Trait">`f9` — the armament/trait skill at the weapon's current break level.</param>
    /// <param name="Imprint">`f13` — the weapon's imprint skill, when the table carries one.</param>
    /// <param name="Effect">`f16` — the weapon's effect skill, when the table carries one.</param>
    public readonly record struct Resolved(ulong Trait, ulong Imprint, ulong Effect)
    {
        public bool IsEmpty => Trait == 0 && Imprint == 0 && Effect == 0;
    }

    /// <summary>
    /// Looks the weapon up in <c>WeaponBreakData</c> and <c>BattleWeaponData</c>, or returns <c>null</c> when the
    /// weapon is in neither (no invented fallback: a wrong skill is worse than an absent one).
    /// </summary>
    /// <param name="tables">Table service; both tables are already loaded and cached.</param>
    /// <param name="weaponDefinition">`WeaponEntity.WeaponId` — the weapon's definition id (the camp record's `f11.f2`).</param>
    /// <param name="breakTimes">`WeaponEntity.BreakTimes` — the break level the record also sends as `f11.f6`.</param>
    /// <param name="gunId">The doll wearing the weapon; decides whether the imprint belongs to her.</param>
    public static Resolved? Resolve(ITableService tables, uint weaponDefinition, int breakTimes, uint gunId)
    {
        if (weaponDefinition == 0) return null;

        uint breakLevel = (uint)Math.Max(breakTimes, 1);

        List<WeaponBreakData> breakRows = tables.GetTable<WeaponBreakData>()
            .Where(row => row.Weapon == weaponDefinition)
            .ToList();

        // Exact break level first; then break 1 (every weapon has one and it is what retail's unlevelled weapons
        // carried); then the lowest break row this weapon does have. Never another weapon's row.
        WeaponBreakData? breakRow =
            breakRows.FirstOrDefault(row => row.BreakNum == breakLevel)
            ?? breakRows.FirstOrDefault(row => row.BreakNum == 1)
            ?? breakRows.OrderBy(row => row.BreakNum).FirstOrDefault();

        BattleWeaponData? battleRow = tables.GetTable<BattleWeaponData>()
            .FirstOrDefault(row => row.Id == weaponDefinition);

        ulong trait = breakRow?.Skill ?? 0;

        // The imprint is the doll's own weapon skill; a weapon made for another doll carries that doll's imprint and
        // retail omits the field rather than handing it to the wrong wearer (5 of 5 captured units).
        bool signatureWeapon = weaponDefinition == gunId * 10 + 3;
        ulong imprint = signatureWeapon ? battleRow?.IHDKEPFCNJB ?? 0 : 0;
        ulong effect = battleRow is { IADBOPNDJMN.Count: > 0 } ? battleRow.IADBOPNDJMN[0] : 0;

        Resolved resolved = new(trait, imprint, effect);
        return resolved.IsEmpty ? null : resolved;
    }
}
