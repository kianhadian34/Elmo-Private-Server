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

        private static readonly Lazy<Dictionary<uint, Entry[]>> Pools = new(Load);

        internal static bool TryGet(uint stageId, out Entry[] pool)
        {
            bool found = Pools.Value.TryGetValue(stageId, out Entry[]? entries);
            pool = entries ?? [];
            return found;
        }

        /// <summary>
        /// One weighted draw. Returns 0 when the pool is empty, so callers can skip the grant instead of inventing a
        /// default attachment.
        /// </summary>
        public static uint Roll(uint stageId)
        {
            if (!TryGet(stageId, out Entry[] pool) || pool.Length == 0) return 0;

            int total = 0;
            foreach (Entry e in pool) total += e.Weight;
            if (total <= 0) return 0;

            int pick = Random.Shared.Next(total);
            foreach (Entry e in pool)
            {
                pick -= e.Weight;
                if (pick < 0) return e.Stc;
            }

            return pool[^1].Stc;
        }

        private static Dictionary<uint, Entry[]> Load()
        {
            Dictionary<uint, Entry[]> pools = [];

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

                    List<Entry> entries = [];
                    foreach (JsonElement e in stage.Value.EnumerateArray())
                    {
                        uint stc = e.GetProperty("stc").GetUInt32();
                        int weight = e.GetProperty("weight").GetInt32();
                        if (stc != 0 && weight > 0) entries.Add(new Entry(stc, weight));
                    }

                    pools[stageId] = [.. entries];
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
