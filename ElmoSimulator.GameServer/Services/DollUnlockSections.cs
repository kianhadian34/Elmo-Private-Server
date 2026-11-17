using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Builds the `SC_CountSection` **achievement** section — the map the client reads to decide whether a per-doll
    /// unlock entry *exists* (Neural Helix gates, dorm unlocks).
    /// </summary>
    /// <remarks>
    /// <para>
    /// **Why this is one place (P365).** The client evaluates a node's `UnlockCondition` against
    /// `SC_CountSection.Counters[Type = Achievement].Rewards`: presence of the id is what makes the entry exist, and it
    /// never compares a level — the red "Doll reaches level N" caption is only the hint printed for an absent id.
    /// </para>
    /// <para>
    /// That section used to be built in two places: inline in `PlayerCounterHandler` (full form) and in
    /// `InventoryCommand` (dorm ids only — no Helix conditions, no Pattern-Remoulder hint). Neither is reached by a gacha
    /// draw, so a doll that arrived **after** login had no entry in the client's map until the next relogin: her Neural
    /// Helix showed "Doll reaches level 1" on every gated node although the server already had her at level 1.
    /// </para>
    /// <para>
    /// Anything that grants a doll in-session must push this section again after the grant (the roster message alone does
    /// not touch the unlock map). Order the bundle as: `SC_Guns` (the doll exists) → this section (her entries exist) →
    /// whatever else the reply carries.
    /// </para>
    /// </remarks>
    public static class DollUnlockSections
    {
        /// <summary>
        /// The single hint in the game whose text is an "Unlocks after reaching Level" line, used by the Pattern
        /// Remoulder slot. For per-doll entries the client reads **presence**; this one has been exercised both ways, so
        /// it is sent `true` (P238).
        /// </summary>
        public const uint PatternRemoulderHint = 398052;

        /// <summary>
        /// One entry per owned doll, keyed by her dorm id (`GunData.POBHEFFJGOP[0]`), plus her Helix condition ids
        /// (`DollConditionCounters.ConditionsByDoll`). Only owned dolls are listed, so nothing is claimed for dolls the
        /// account does not have.
        /// </summary>
        public static SC_CountSection BuildAchievementSection(IEnumerable<GunEntity> guns,
            ITableService tableService)
        {
            SC_CountSection section = new()
            {
                Counters =
                {
                    new CommonQuestCounters
                    {
                        Type = CommonQuestCounters.Types.Type.Achievement,
                        Rewards = { },
                        PhaseRewards = { },
                        JGOJBNHMJJH = { },
                    },
                },
            };

            Dictionary<uint, SortedSet<uint>> conditionsByDoll = DollConditionCounters.ConditionsByDoll(tableService);
            List<GunData> gunData = tableService.GetTable<GunData>();

            foreach (GunEntity gun in guns)
            {
                // A doll with no GunData row cannot be keyed by dorm id; skipping is better than throwing inside a
                // reply that other screens are waiting on.
                GunData? row = gunData.FirstOrDefault(g => g.Id == gun.GunId);
                if (row is null || row.POBHEFFJGOP.Count == 0) continue;

                section.Counters[0].Rewards[row.POBHEFFJGOP[0]] = false;

                if (!conditionsByDoll.TryGetValue(gun.GunId, out SortedSet<uint>? conditions)) continue;

                foreach (uint condition in conditions)
                    section.Counters[0].Rewards[condition] = false;
            }

            section.Counters[0].Rewards[PatternRemoulderHint] = true;

            return section;
        }
    }
}
