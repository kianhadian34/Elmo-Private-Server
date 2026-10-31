using System.Text.Json;
using Serilog;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// The attachment drop table for the Target Study ladder (`SimCombat` missions 27101–27108), generated from the
    /// client's own tables (P320).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Derivation, so this file can be rebuilt rather than trusted blindly: for each stage, `StageData.f18` names drop
    /// packages (`900N` plus `10022`/`10023`); each package row in `DropPackageData` is a list of
    /// <c>'id:count:weight'</c> entries; the entries whose id is a `WeaponModData` row are attachment definitions.
    /// Each stage yields 168 of them, and their weights shift with the stage (9,666 on 27101 down to 3,833 on 27108),
    /// which is why the ladder gets better as it climbs.
    /// </para>
    /// <para>
    /// The file lives next to the assembly because the table formats are decoded in Python tooling, not at runtime:
    /// `tools/ntrtables` reads them, the server only consumes the result. Regenerate it if the client build changes.
    /// </para>
    /// </remarks>
    public static class TargetStudyPools
    {
        internal sealed record Entry(uint Stc, int Weight, uint Slot);

        internal sealed record ItemEntry(uint Id, int Count, int Weight);

        internal sealed record StagePool(Entry[] Mods, ItemEntry[] Items);

        private static readonly Lazy<Dictionary<uint, StagePool>> Pools = new(Load);

        /// <summary>
        /// One weighted draw from the stage's attachment pool. Returns 0 when the stage has no pool, so the caller can
        /// skip the grant instead of inventing a default attachment.
        /// </summary>
        public static uint Roll(uint stageId)
        {
            if (!Pools.Value.TryGetValue(stageId, out StagePool? pool) || pool.Mods.Length == 0) return 0;
            return WeightedPick(pool.Mods, e => e.Weight, e => e.Stc);
        }

        /// <summary>
        /// One weighted draw per distinct item in the stage's drop packages, skipping outcomes that roll a count of
        /// zero — the tables encode "nothing" as its own weighted entry, so a zero is a miss, not an error.
        /// </summary>
        public static List<(uint Id, int Count)> RollItems(uint stageId)
        {
            List<(uint, int)> granted = [];
            if (!Pools.Value.TryGetValue(stageId, out StagePool? pool)) return granted;

            foreach (IGrouping<uint, ItemEntry> group in pool.Items.GroupBy(i => i.Id))
            {
                ItemEntry[] options = [.. group];
                ItemEntry picked = WeightedPick(options, e => e.Weight, e => e);
                if (picked.Count > 0) granted.Add((picked.Id, picked.Count));
            }

            return granted;
        }

        /// <summary>
        /// Whether a dropped definition of this id carries a **set effect** in `mod_suit_power_id` (P350).
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Measured from retail's own account** (1,097 mods cross-tabbed by slot/set): every mod in **slot 53 (set
        /// 531)** carries a power — the full spread 1–16 — while **every mod in slot 54 (set 541) has the field absent**,
        /// 292 of 292. Same for slot 43 (powers 1–16) against slot 44 (absent, 4 of 4). So a family's *secondary* slot
        /// (the even number of the pair) does not carry a set effect at all.
        /// </para>
        /// <para>
        /// This server used to stamp the chosen suit power onto **every** drop, which gave muzzles a Burn Boost effect
        /// they can never have in retail — and since the lock plan's row key is the power, those muzzles then matched a
        /// Burn rule and arrived locked (operator's report, P350).
        /// </para>
        /// </remarks>
        public static bool CarriesSetEffect(uint stc)
        {
            uint slot = SlotFor(stc);

            // 0 = unknown definition: keep the effect, the pre-P350 behaviour, rather than silently dropping it.
            return slot == 0 || slot % 2 == 1;
        }

        /// <summary>The definition's slot (`WeaponModData.f15`), or 0 when the id is not in any loaded pool.</summary>
        private static uint SlotFor(uint stc)
        {
            foreach (StagePool pool in Pools.Value.Values)
                foreach (Entry entry in pool.Mods)
                    if (entry.Stc == stc) return entry.Slot;

            return 0;
        }

        private static TResult WeightedPick<TItem, TResult>(TItem[] pool, Func<TItem, int> weight,
            Func<TItem, TResult> result)
        {
            int total = 0;
            foreach (TItem e in pool) total += weight(e);
            if (total <= 0) return result(pool[^1]);

            int pick = Random.Shared.Next(total);
            foreach (TItem e in pool)
            {
                pick -= weight(e);
                if (pick < 0) return result(e);
            }

            return result(pool[^1]);
        }

        private static Dictionary<uint, StagePool> Load()
        {
            Dictionary<uint, StagePool> pools = [];

            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Data", "target-study-pools.json");
                if (!File.Exists(path))
                {
                    Log.Warning("TargetStudyPools: {Path} is missing; Target Study missions will grant nothing", path);
                    return pools;
                }

                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (JsonProperty stage in doc.RootElement.EnumerateObject())
                {
                    if (!uint.TryParse(stage.Name, out uint stageId)) continue;

                    List<Entry> mods = [];
                    foreach (JsonElement e in stage.Value.GetProperty("mods").EnumerateArray())
                    {
                        uint stc = e.GetProperty("stc").GetUInt32();
                        int weight = e.GetProperty("weight").GetInt32();
                        uint slot = e.TryGetProperty("slot", out JsonElement slotElement) ? slotElement.GetUInt32() : 0;
                        if (stc != 0 && weight > 0) mods.Add(new Entry(stc, weight, slot));
                    }

                    List<ItemEntry> items = [];
                    if (stage.Value.TryGetProperty("items", out JsonElement itemsElement)
                        && itemsElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement e in itemsElement.EnumerateArray())
                        {
                            uint id = e.GetProperty("id").GetUInt32();
                            int count = e.GetProperty("count").GetInt32();
                            int weight = e.GetProperty("weight").GetInt32();
                            if (id != 0 && weight > 0) items.Add(new ItemEntry(id, count, weight));
                        }
                    }

                    pools[stageId] = new StagePool([.. mods], [.. items]);
                }

                Log.Information("TargetStudyPools: {Stages} stage pool(s) loaded", pools.Count);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TargetStudyPools: failed to load the drop table; missions will grant nothing");
            }

            return pools;
        }
    }
}
