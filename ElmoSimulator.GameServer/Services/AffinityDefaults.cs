using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Common.Utils;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Puts every doll at affinity level 9 — the maximum — and gives her the Affinity Key that level earns.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **NTR overrides retail.** Retail starts a doll at affinity level 1 with 0 exp and the player raises it with
    /// gifts (`CS_LoveSendGift` 21801). This server grants the cap up front, at the operator's request, so the
    /// per-level rewards (stats and the Affinity Key) are present without a gifting grind. Do not "restore retail
    /// parity" here without reading this paragraph: the starting level is deliberate.
    /// </para>
    /// <para>
    /// **Where the numbers come from.** `LoveLevelData` is the curve: `ABOJJOJODME` is the cumulative exp required to
    /// leave each level (840, 2 800, 6 720, 12 600, 13 300, 14 700, 17 500, 41 500) and level 9 has no requirement,
    /// so it is the cap. The client renders the bar as `exp - need(level - 1)`, i.e. exp is cumulative and a level's
    /// bar starts at its floor — which is why a capped doll is stored at **41 500**, the floor of level 9, not at 0.
    /// </para>
    /// <para>
    /// **The stats are not sent by the server.** The doll record has no stat vector (`curr_property`/`curr_max_property`
    /// exist only on `DarkZonePlayer`), so the client derives the affinity bonuses itself from
    /// `LovePropertyGroupByGunIdData` → `PropertyData` (Attack/Health/Defense per level band) using the level in
    /// `Gun.love`. Raising the level is therefore all this class has to do for them; if a stat screen still disagrees,
    /// the gap is in the projection, not here.
    /// </para>
    /// <para>
    /// **The key is a universal key, not an item.** `TalentKeyData` rows with `TalentKeyType = 4` are the Affinity
    /// Keys, bound to one doll (`field 15 = doll id`) and numbered `910000 + dollId` — `911060` for Phaetusa,
    /// `911017` for Groza. The affinity panel prints them as **Claimed** from the level that grants them (**5**, the
    /// Covenant level), and the player owns them account-wide: they are listed in `SC_PublicTalentSkillItems` by
    /// `PublicTalentHandler.Build`, the same list the Common Keys use. Granting them into `Items` does nothing
    /// visible — keys are not bag items — so that is deliberately not done here.
    /// </para>
    /// </remarks>
    internal static class AffinityDefaults
    {
        /// <summary>Affinity level every doll is created at — the cap (`LoveLevelData` has rows 1…9).</summary>
        public const uint Level = 9;

        /// <summary>
        /// Affinity level that grants the doll's Affinity Key. The affinity panel draws the key on level 5 (the
        /// Covenant level, `LoveLevelData.f9 = 1`, FX `FX_Love_Vow`), so the key is listed once a doll reaches it.
        /// </summary>
        public const uint KeyLevel = 5;

        /// <summary>
        /// Cumulative exp at that level. `LoveLevelData[8].ABOJJOJODME = 41500`; level 9 has no next requirement, and
        /// storing the floor is what makes the bar read 0 for a freshly capped doll.
        /// </summary>
        public const long FloorExp = 41500;

        /// <summary>Base of the doll-bound Affinity Key ids (`TalentKeyData.TalentKeyType = 4`).</summary>
        public const uint KeyBase = 910000;

        /// <summary>
        /// The Covenant Ring (`ItemData` 300001, type 4) — the item the Covenant panel's first requirement asks the
        /// player to hold ("Hold 1 Covenant Ring"). `LoveConfigData.f7` names the same id.
        /// </summary>
        public const uint CovenantRingItem = 300001;

        /// <summary>
        /// Forms the Covenant. `Gun.love.f4` is the flag the client paints the hand ring and the 5 % endowment from,
        /// `f5` the date `SC_LoveVow` echoes; the timestamp is the server's advertised clock so it cannot sit in the
        /// future relative to `SC_Sync`.
        /// </summary>
        public static bool ApplyCovenant(GunEntity gun)
        {
            if (gun.IsCovenanted && gun.CovenantTime != 0) return false;

            gun.IsCovenanted = true;
            gun.CovenantTime = StaticConfig.ServerTimeUnix;

            return true;
        }

        /// <summary>Ensures the account holds one Covenant Ring. Idempotent.</summary>
        public static bool EnsureCovenantRing(ElmoSimulatorDbContext db, uint uid)
        {
            bool held = db.Items.Any(item =>
                EF.Property<uint>(item, "AccountUid") == uid && item.ItemId == CovenantRingItem);

            if (held) return false;

            ItemEntity ring = new() { ItemId = CovenantRingItem, Count = 1, Type = 4 };

            db.Items.Add(ring);
            db.Entry(ring).Property("AccountUid").CurrentValue = uid;

            Log.Information("AffinityDefaults: granted Covenant Ring {Item} (uid {Uid})", CovenantRingItem, uid);

            return true;
        }

        /// <summary>Raises a doll to the cap. Returns true when it changed the entity, so the caller can save.</summary>
        public static bool Apply(GunEntity gun)
        {
            if (gun.LoveLevel >= Level && gun.LoveExp >= FloorExp) return false;

            gun.LoveLevel = Level;
            gun.LoveExp = FloorExp;

            return true;
        }

        /// <summary>
        /// The doll's Affinity Key id, or 0 when the table has no type-4 row for her, or when the doll has not reached
        /// the level that grants it (<see cref="KeyLevel"/>).
        /// </summary>
        public static uint KeyId(ITableService tables, uint gunId, uint loveLevel)
        {
            if (loveLevel < KeyLevel) return 0;

            uint keyId = KeyBase + gunId;

            return tables.GetTable<TalentKeyData>().Any(row =>
                row.TalentKeyId == keyId && row.TalentKeyType == 4)
                ? keyId
                : 0;
        }
    }
}
