namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// The Control Room's dispatch level, and the table block its buff ladder lives in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **The level is a number the account carries, not a message** — `SC_ControlRoomInfo.Level` (also the panel's
    /// "Lv.N" dropdown in the Upgrade Preview). Retail's maxed account reads **36**; this server had it hardcoded to
    /// `1`, which is why the room offered only the Lv.1 ladder.
    /// </para>
    /// <para>
    /// **The ladder is `PropertyData[510000 + level]`**, one row per level, with a value per class per stat:
    /// </para>
    /// <list type="table">
    /// <item><term>attack</term><description>`f83` Bulwark · `f85` Vanguard · `f87` Support · `f89` Sentinel</description></item>
    /// <item><term>health</term><description>`f91` Bulwark · `f93` Vanguard · `f95` Support · `f97` Sentinel</description></item>
    /// <item><term>defence</term><description>`f99` Bulwark · `f101` Vanguard · `f103` Support · `f105` Sentinel</description></item>
    /// </list>
    /// <para>
    /// The class order is the one `LanguagePropertyData` uses (`guard` / `scout` / `assist` / `suppress`) and the same one
    /// `GunData.Duty` numbers (1 Bulwark, 2 Vanguard, 3 Support, 4 Sentinel). **At Lv.1 only the Vanguard fields are
    /// present** (16 / 48 / 16), which is why the buff looked class-exclusive for so long; at Lv.36 all four classes are
    /// filled — Bulwark 168 / 720 / 270, Vanguard 192 / 576 / 192, Support 183 / 618 / 240, Sentinel 231 / 519 / 222.
    /// </para>
    /// </remarks>
    public static class DispatchDefaults
    {
        /// <summary>Retail's maxed dispatch level (the operator's own account).</summary>
        public const uint Level = 36;

        /// <summary>`PropertyData` row id is this plus the level.</summary>
        public const uint LevelPropertyBase = 510000;
    }
}
