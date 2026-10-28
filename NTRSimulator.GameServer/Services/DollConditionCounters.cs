using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// Builds the player counters that carry the per-doll dorm-pose and Neural-Helix unlock conditions.
    /// </summary>
    /// <remarks>
    /// Recovered from the live server (`retail6` capture, 2026-10-28). The client decides whether a pose or a helix
    /// node is unlocked from a <c>PlayerCounter</c> whose watcher names a condition id — **not** from the doll's
    /// level. Retail's counter 4 watches <c>s1:410171</c> and <c>s1:410172</c>, which are exactly the
    /// <c>unlockType</c> values on Groza's two locked dorm poses.
    ///
    /// The condition id encodes the doll: <c>4&lt;dollId&gt;&lt;tier&gt;</c> — <c>410081</c> = doll 1008 tier 1,
    /// <c>410171</c> = doll 1017 tier 1, <c>410621</c> = doll 1062 tier 1. Ids are read from the client's own
    /// `DormFormationData.unlockType` rather than recomputed, so only conditions the client will ask about exist.
    ///
    /// Retail reports <c>DNGBLDDNGIN = 58</c> and <c>BBFIKDDGMFN = [58, dollId]</c> on these counters — confirmed
    /// byte-exactly in steam7 (Krolik, doll 1001) after first misreading the packed varint;
    /// only <c>counter.Params.value</c> varies (34 for Groza, 60 for Nemesis, 1 for Krolik) and its meaning is not
    /// yet established. Until it is, the condition is reported satisfied.
    /// </remarks>
    public static class DollConditionCounters
    {
        /// <summary>Base id, far above the ids used by the captured static block so they cannot collide.</summary>
        public const uint IdBase = 900000;

        /// <summary>The satisfaction value retail uses for these counters.</summary>
        public const uint DefinitionId = 58;

        /// <summary>
        /// Counters copied verbatim from the live server, keyed by the doll they belong to.
        /// </summary>
        /// <remarks>
        /// Retail's counter ids are not derived from the doll (Groza's is 4, Nemesis's is 1, Krolik's is 23), and the
        /// value in `counter.Params.value` differs per doll (34, 60, 1). Our first attempt invented ids from 900000
        /// with a uniform value of 58 and the poses stayed locked, so the id and/or value are part of the lookup and
        /// these are reproduced exactly.
        /// </remarks>
        private static readonly Dictionary<uint, (uint CounterId, int Value, uint[] Conditions)> RetailCounters = new()
        {
            [1008] = (1, 60, [410081, 410082]),   // Nemesis
            [1017] = (4, 34, [410171, 410172]),   // Groza
            [1001] = (23, 1, [410011, 410012]),   // Krolik
        };

        /// <summary>Condition id → owning doll id, taken from the dorm formation table and the helix trees.</summary>
        public static Dictionary<uint, SortedSet<uint>> ConditionsByDoll(ITableService tables)
        {
            Dictionary<uint, SortedSet<uint>> conditionsByDoll = new();

            foreach (DormFormationData row in tables.GetTable<DormFormationData>())
            {
                uint condition = row.UnlockType;
                uint dollId = row.ALGACOIICPI;

                if (condition == 0 || dollId == 0) continue;

                string text = condition.ToString();
                if (text.Length < 3 || text[0] != '4') continue;
                if (!uint.TryParse(text.Substring(1, text.Length - 2), out uint owner)) continue;
                if (owner != dollId) continue;

                if (!conditionsByDoll.TryGetValue(dollId, out SortedSet<uint>? conditions))
                    conditionsByDoll[dollId] = conditions = new SortedSet<uint>();

                conditions.Add(condition);
            }

            // Neural Helix nodes carry their own condition ids (Groza: 401702..401706, Lewis: 406401..406410) and
            // the client resolves each one through a counter, exactly like the dorm poses. Only the tree's ROOT is
            // ever free (Groza's root has `unlock_condition = 0`, Lewis's root requires 406401), which is why one
            // doll's first node lights up while another's does not — a fact that pointed straight at this gap.
            Dictionary<uint, uint> dollByTree = new();

            foreach (SquadTalentGunData row in tables.GetTable<SquadTalentGunData>())
            {
                if (row.SquadTalentTreeId == 0) continue;
                dollByTree[row.SquadTalentTreeId] = row.Id;
            }

            foreach (SquadTalentGroupData row in tables.GetTable<SquadTalentGroupData>())
            {
                if (row.UnlockCondition == 0) continue;

                // Point ids are `<treeId><group><index>` (1005001001 → tree 1005), and SquadTalentTreeId uses the
                // same 1005/1047 numbering, so the tree id is recovered from the point's group.
                uint treeId = row.SquadTalentTreeGroup / 1000;

                if (!dollByTree.TryGetValue(treeId, out uint dollId)) continue;

                if (!conditionsByDoll.TryGetValue(dollId, out SortedSet<uint>? conditions))
                    conditionsByDoll[dollId] = conditions = new SortedSet<uint>();

                conditions.Add(row.UnlockCondition);
            }

            return conditionsByDoll;
        }

        /// <summary>Appends one condition counter per owned doll and condition.</summary>
        public static void Append(SC_PlayerCounterSync reply, IEnumerable<GunEntity> guns, ITableService tables)
        {
            Dictionary<uint, SortedSet<uint>> conditionsByDoll = ConditionsByDoll(tables);

            // The doll's level goes into `Params.level` on every counter we emit. Retail does exactly this on the
            // per-doll level counter (`num.level = 8` for a level-8 Groza); omitting it made the client read level 0
            // and render even a "Doll reaches level 1" requirement in red (see docs/player-counters.md §6).
            Dictionary<uint, uint> levelByDoll = new();

            HashSet<uint> owned = new();

            foreach (GunEntity gun in guns)
            {
                owned.Add(gun.GunId);
                levelByDoll[gun.GunId] = (uint)gun.Level;
            }

            uint nextId = IdBase;

            foreach (uint dollId in owned.OrderBy(id => id))
            {
                if (!conditionsByDoll.TryGetValue(dollId, out SortedSet<uint>? conditions)) continue;

                // Retail's own counter for this doll, reproduced verbatim (id, value, watcher set) when known.
                if (RetailCounters.TryGetValue(dollId, out (uint CounterId, int Value, uint[] Conditions) known))
                {
                    PlayerCounter retailShaped = new() { Id = known.CounterId };

                    foreach (uint condition in known.Conditions)
                    {
                        retailShaped.Watchers.Add(new PlayerCounter.Types.Watcher
                        {
                            SystemId = (PlayerCounterSystem)1,
                            UniqueId = condition,
                            Focused = true,
                            GBBABCAJHBL = condition,
                        });
                    }

                    retailShaped.Counter = new PlayerCounter.Types.Counter
                    {
                        Id = known.CounterId,
                        Num = new PlayerCounter.Types.Params
                        {
                            Value = (int)(levelByDoll.TryGetValue(dollId, out uint knownLevel) ? knownLevel : 0),
                            Level = (int)(levelByDoll.TryGetValue(dollId, out _) ? knownLevel : 0),
                        },
                        // steam7 (live retail, 2026-10-28), Krolik's level counter:
                        //   counter{ id=17, watchers=[s1:50078, s1:400101..400109], num{ level=6 },
                        //            BBFIKDDGMFN=[58, 1001] }
                        // and her value counter: num{ value=6 }, DNGBLDDNGIN=58, BBFIKDDGMFN=[58, 1001].
                        // `32 03 3a e9 07` is PACKED: 0x3a = 58, then 0xe9 0x07 = 1001. Reading it as one
                        // number is what made an earlier revision delete these — both fields are retail's.
                        DNGBLDDNGIN = DefinitionId,
                        BBFIKDDGMFN = { (int)DefinitionId, (int)dollId },
                    };

                    reply.Counters.Add(retailShaped);
                    continue;
                }

                foreach (uint condition in conditions)
                {
                    uint counterId = nextId++;

                    reply.Counters.Add(new PlayerCounter
                    {
                        Id = counterId,
                        Watchers =
                        {
                            new PlayerCounter.Types.Watcher
                            {
                                SystemId = (PlayerCounterSystem)1,
                                UniqueId = condition,
                                Focused = true,
                                GBBABCAJHBL = condition,
                            },
                        },
                        Counter = new PlayerCounter.Types.Counter
                        {
                            Id = counterId,
                            Num = new PlayerCounter.Types.Params
                            {
                                Value = (int)(levelByDoll.TryGetValue(dollId, out uint genericLevel) ? genericLevel : 0),
                                Level = (int)(levelByDoll.TryGetValue(dollId, out _) ? genericLevel : 0),
                            },
                            DNGBLDDNGIN = DefinitionId,
                            BBFIKDDGMFN = { (int)DefinitionId, (int)dollId },
                        },
                    });
                }
            }
        }
    }
}
