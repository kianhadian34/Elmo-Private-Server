using System.Text.Json;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Writes one machine-readable <c>battle</c> record per deploy — the input half of the MakiDamageMeter dataset.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The collector in <c>MakiDamageMeter/</c> observes the *outcomes* (damage per hit) inside the client, but it cannot
    /// know the *inputs* — the exact stat block, the skill ids, the seed. This server does, so it writes them here at the
    /// moment the fight is committed, and the two files are joined on <c>battle_id</c> / capture time.
    /// </para>
    /// <para>
    /// Output is JSONL (one object per line) in <c>ELMO_BATTLE_LOG</c> if set, else <c>artifacts/battles/battles.jsonl</c>
    /// next to the running binary's repository root. Appending is guarded by a lock: deploys can overlap when two clients
    /// are connected.
    /// </para>
    /// <para>
    /// Schema: <c>docs/MakiDamageMeter/03-dataset-schema.md</c>. Field names there are the contract; do not rename one
    /// here without changing that document and the collector together.
    /// </para>
    /// </remarks>
    internal static class BattleRecordWriter
    {
        private static readonly object Gate = new();

        /// <summary>Attribute ids of <c>f22</c> that the dataset names, so a consumer does not have to guess.</summary>
        private static readonly Dictionary<int, string> AttributeNames = new()
        {
            [1] = "atk",
            [2] = "hp",
            [4] = "def",
            [6] = "stability",
            [8] = "ap",
            [9] = "crit",
            [10] = "crit_dmg",
            [15] = "atk_pct",
            [24] = "something_24",
            [29] = "atk_pct_src",
            [30] = "hp_pct_src",
            [33] = "def_pct_src",
            [55] = "pattern_atk_tier",
            [56] = "pattern_hp_tier",
            [57] = "pattern_def_tier",
            [71] = "boost",
            [77] = "mobility",
        };

        internal static void Write(
            Connection connection,
            StageBattle battle,
            IReadOnlyList<(uint Point, uint Gun)> deployed,
            IReadOnlyDictionary<uint, GunEntity> gunsById,
            IReadOnlyDictionary<uint, (byte[] Map, Dictionary<int, ulong> Values)> statMaps,
            IReadOnlyDictionary<uint, byte[]> skillLists,
            IReadOnlyDictionary<uint, byte[]> keySkills,
            IReadOnlyDictionary<uint, byte[]> boostSkills)
        {
            if (connection.Account is null) return;

            try
            {
                Dictionary<string, object?> record = new()
                {
                    ["schema"] = 1,
                    ["kind"] = "battle",
                    ["battle_id"] = $"b{battle.Id}",
                    ["captured_at"] = DateTimeOffset.Now.ToString("O"),
                    ["uid"] = connection.Account.Uid,
                    ["stage_id"] = battle.StcStageId,
                    ["seed"] = battle.RandomSeed,
                    ["lineup"] = deployed.Select(entry => LineupEntry(entry, gunsById, statMaps, skillLists, keySkills, boostSkills)).ToList(),
                    ["source"] = "server",
                    ["enemies_source"] = "unknown",
                };

                string line = JsonSerializer.Serialize(record);

                lock (Gate)
                {
                    string path = OutputPath();
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.AppendAllText(path, line + Environment.NewLine);
                }

                Serilog.Log.Information(
                    "BattleRecord: wrote {Count} doll(s) for battle {Battle} (stage {Stage}, seed {Seed})",
                    deployed.Count, record["battle_id"], battle.StcStageId, battle.RandomSeed);
            }
            catch (Exception error)
            {
                // A dataset write must never cost the player a battle.
                Serilog.Log.Warning("BattleRecord: could not write the record: {Error}", error.Message);
            }
        }

        private static Dictionary<string, object?> LineupEntry(
            (uint Point, uint Gun) entry,
            IReadOnlyDictionary<uint, GunEntity> gunsById,
            IReadOnlyDictionary<uint, (byte[] Map, Dictionary<int, ulong> Values)> statMaps,
            IReadOnlyDictionary<uint, byte[]> skillLists,
            IReadOnlyDictionary<uint, byte[]> keySkills,
            IReadOnlyDictionary<uint, byte[]> boostSkills)
        {
            gunsById.TryGetValue(entry.Gun, out GunEntity? gun);

            Dictionary<string, ulong> stats = new();
            if (statMaps.TryGetValue(entry.Gun, out (byte[] Map, Dictionary<int, ulong> Values) map))
            {
                foreach (KeyValuePair<int, ulong> pair in map.Values)
                {
                    stats[AttributeNames.TryGetValue(pair.Key, out string? name) ? name : $"attr_{pair.Key}"] = pair.Value;
                }
            }

            return new Dictionary<string, object?>
            {
                ["gun_id"] = entry.Gun,
                ["slot"] = entry.Point,
                ["level"] = gun?.Level ?? 0,
                ["gun_class"] = gun?.GunClass ?? 0,
                ["weapon_stc_id"] = gun?.WeaponId ?? 0,
                ["stats"] = stats,
                ["skills"] = Decode(skillLists, entry.Gun),
                ["key_skills"] = Decode(keySkills, entry.Gun),
                ["boost_skills"] = Decode(boostSkills, entry.Gun),
            };
        }

        /// <summary>Packed varints (protobuf <c>repeated uint32</c>) to a plain list, for readability in the dataset.</summary>
        private static List<uint> Decode(IReadOnlyDictionary<uint, byte[]> source, uint gun)
        {
            List<uint> values = [];

            if (!source.TryGetValue(gun, out byte[]? packed) || packed.Length == 0) return values;

            ulong accumulator = 0;
            int shift = 0;

            foreach (byte octet in packed)
            {
                accumulator |= (ulong)(octet & 0x7F) << shift;

                if ((octet & 0x80) != 0)
                {
                    shift += 7;
                    continue;
                }

                values.Add((uint)accumulator);
                accumulator = 0;
                shift = 0;
            }

            return values;
        }

        private static string OutputPath()
        {
            string? configured = Environment.GetEnvironmentVariable("ELMO_BATTLE_LOG");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;

            // CurrentDirectory is the repository root under scripts/run-server-global-3.0.cmd, which keeps the dataset
            // out of bin/ where a clean would delete it.
            return Path.Combine(Environment.CurrentDirectory, "artifacts", "battles", "battles.jsonl");
        }
    }
}
