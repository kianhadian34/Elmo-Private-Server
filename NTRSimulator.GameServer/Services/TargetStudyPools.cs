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
        internal sealed record Entry(uint Stc, int Weight);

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
                        if (stc != 0 && weight > 0) mods.Add(new Entry(stc, weight));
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
