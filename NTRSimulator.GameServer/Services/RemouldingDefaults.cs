using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// The Remoulding Pattern (Growth Data): per-doll pattern level, core level and the six plugin slots.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **What the client needs to draw the panel.** `Gun.f55 grass_group = { idx, plugin_uids, core_level }` — with no
    /// `grass_group` at all the Overview slot prints "Unlocks after reaching Level 55" on a level-60 doll and the whole
    /// feature reads as level-gated (P376 measured this; the hint is `HintData[398052]` → "Unlocks after reaching
    /// Level 55", a static Growth Data tooltip string, not a level comparison). `idx` is the PATTERN level, not the
    /// doll's combat level.
    /// </para>
    /// <para>
    /// **A plugin is a rolled instance, not a definition.** `GunRemouldingPlugin` is
    /// `{ id (instance uid), stc_id, ACEIFDEGLMH (two rolled ids), gun_id, MDFIDAFPBJN }`, and the two values in
    /// `ACEIFDEGLMH` differ between two copies of the same `stc_id` — the capture below holds `983101` three times with
    /// three different pairs. Filling those two slots with `PluginData`'s definition ids (`f7`/`f8`) is what made every
    /// entry render as **corrupt** in the live panel, so the rolling data has to come from somewhere real: this build
    /// has no roll table, so the captured instances are used verbatim.
    /// </para>
    /// <para>
    /// **NTR override:** every doll is created at the pattern cap retail's own maxed doll carries (`idx 60`,
    /// `core_level 19` — `steam6` doll 1048), in the same spirit as the affinity cap. Retail starts at `idx 0` with no
    /// Growth Data at all.
    /// </para>
    /// </remarks>
    internal static class RemouldingDefaults
    {
        /// <summary>Pattern level every doll carries. Retail's maxed doll (steam6, 1048) is `idx 60`.</summary>
        public const uint PatternLevel = 60;

        /// <summary>Core level every doll carries. Retail's maxed doll carries `core_level 19`.</summary>
        public const uint CoreLevel = 19;

        /// <summary>Slot count in `grass_group.plugin_uids` (the panel draws six).</summary>
        public const int Slots = 6;

        /// <summary>
        /// The account's Growth Data inventory, captured from a retail session: instance uid, `stc_id`, and the two
        /// rolled ids the client resolves the plugin's stats from.
        /// </summary>
        private static readonly (ulong Id, uint StcId, uint Roll1, uint Roll2)[] Inventory =
        [
            (1835910277177040896UL, 983201u, 1200201u, 2300501u),
            (1846099719155113984UL, 984102u, 1100302u, 2100701u),
            (1843288636979699712UL, 983301u, 1300101u, 2100201u),
            (1839071274439041024UL, 983101u, 1100201u, 2100301u),
            (1829565371798020096UL, 984202u, 1200402u, 2400701u),
            (1846544928750985216UL, 983101u, 1100401u, 2300501u),
            (1845186142339620864UL, 984302u, 1300302u, 2200201u),
            (1830929806184701952UL, 983101u, 1100301u, 2400201u),
            (1832835441797128192UL, 983301u, 1300401u, 2100701u),
            (1845005422894800896UL, 984302u, 1300402u, 2300801u),
            (1858088292359102464UL, 983101u, 1100301u, 2400101u),
            (1836550333413744640UL, 983401u, 1400101u, 2300101u),
            (1841010189906501632UL, 984402u, 1400202u, 2100201u),
            (1835280701670318080UL, 984202u, 1200302u, 2200701u),
            (1838893343599255552UL, 984402u, 1400102u, 2200301u),
            (1842370612705648640UL, 984402u, 1400102u, 2100601u),
            (1857996740069711872UL, 983301u, 1300401u, 2200801u),
            (1843288855838482432UL, 984402u, 1400302u, 2200801u),
            (1834636826666622976UL, 983101u, 1100101u, 2100801u),
            (1845459095485702144UL, 984202u, 1200202u, 2400401u),
            (1840808736761864192UL, 983401u, 1400201u, 2400201u),
            (1842370402064556032UL, 983101u, 1100101u, 2200601u),
            (1830196550596321280UL, 983401u, 1400301u, 2400401u),
            (1831464973352591360UL, 983401u, 1400401u, 2300401u),
            (1842097119480012800UL, 985102u, 1100203u, 2400101u),
            (1827044870051618816UL, 984302u, 1300302u, 2200101u),
            (1834013572877803520UL, 983101u, 1100201u, 2200701u),
            (1856336655181438976UL, 983201u, 1200301u, 2100301u),
            (1845640086511706112UL, 984302u, 1300302u, 2300501u),
            (1828925846182715392UL, 985102u, 1100303u, 2400202u),
            (1826204793002024960UL, 983401u, 1400301u, 2400201u),
            (1826383457987616768UL, 983401u, 1400101u, 2400201u),
            (1833379456729767936UL, 983201u, 1200301u, 2200401u),
            (1844548013226221568UL, 984102u, 1100102u, 2300101u),
            (1845818391211827200UL, 984202u, 1200302u, 2200101u),
            (1839905421879435264UL, 984402u, 1400302u, 2100401u),
            (1846545133357522944UL, 984302u, 1300302u, 2400201u),
            (1832285033641041920UL, 983201u, 1200301u, 2300501u),
            (1837905451422867456UL, 984302u, 1300202u, 2100301u),
            (1827847029261361152UL, 983401u, 1400101u, 2300701u),
            (1828489963575992320UL, 983301u, 1300101u, 2200601u),
        ];

        /// <summary>Raises a doll to the capped pattern state. Returns true when it changed the entity.</summary>
        public static bool Apply(GunEntity gun)
        {
            bool changed = false;

            if (gun.RemouldIdx < PatternLevel)
            {
                gun.RemouldIdx = PatternLevel;
                changed = true;
            }

            if (gun.RemouldCoreLevel < CoreLevel)
            {
                gun.RemouldCoreLevel = CoreLevel;
                changed = true;
            }

            return changed;
        }

        /// <summary>True when <paramref name="pluginUid"/> is one of the account's Growth Data instances.</summary>
        public static bool OwnsPlugin(ulong pluginUid) =>
            Inventory.Any(entry => entry.Id == pluginUid);

        /// <summary>
        /// Builds the plugin list the panel draws: every captured instance, with `gun_id` set on the copies installed in
        /// a doll's pattern slot.
        /// </summary>
        public static List<GunRemouldingPlugin> BuildPlugins(
            IInventoryService inventoryService, ITableService tables, uint uid)
        {
            Dictionary<ulong, uint> installedOn = [];

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(uid))
            {
                foreach (ulong slotUid in gun.RemouldPluginUids)
                {
                    if (slotUid != 0) installedOn[slotUid] = gun.GunId;
                }
            }

            List<GunRemouldingPlugin> plugins = [];

            foreach ((ulong id, uint stcId, uint roll1, uint roll2) in Inventory)
            {
                plugins.Add(new GunRemouldingPlugin
                {
                    Id = id,
                    StcId = stcId,
                    ACEIFDEGLMH = { roll1, roll2 },
                    GunId = installedOn.TryGetValue(id, out uint gunId) ? gunId : 0,
                    MDFIDAFPBJN = false,
                });
            }

            return plugins;
        }
    }
}
