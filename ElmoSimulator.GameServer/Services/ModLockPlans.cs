using System.Collections.Concurrent;
using System.Text.Json;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// The attachment lock plan an account edits in the in-game dialog (P347).
    /// </summary>
    /// <remarks>
    /// <para>
    /// **The plan is sixteen rows of rules.** Each row is a <see cref="SimCombatMythicInfo"/> keyed by
    /// `BEFHELAINLN` (1..16) holding a map of entries, and each entry is a rule: `CEAEBKMHDCJ` = the **attribute ids**
    /// the attachment must carry, `IFKCJEAGCFH` = **how many** of them must match. The operator's rule in table form:
    /// "a Burn Boost attachment with Crit, ATK and ATK%", and the row key is the **mod power** (Burn Boost = 8,
    /// `WeaponPart_ModPower_Fire`).
    /// </para>
    /// <para>
    /// **Never send a rule with an empty attribute list.** Tried in P354 as a way to give every set card a plan row; the
    /// client's handler threw `ArgumentOutOfRangeException` (index) and then `NullReferenceException` while opening the
    /// dialog's settings, i.e. a client crash caused by our payload. Rows without rules must be sent **without** a map
    /// entry, exactly as retail's reply does.
    /// </para>
    /// <para>
    /// The dialog edits the plan with `CS_SetGunWeaponModLockPlan` (11148) and `CS_DelGunWeaponModLockPlan` (11150);
    /// each answers with the updated row. The switch is `CS/SC_GunWeaponModLockPlan` (11144/11145).
    /// </para>
    /// <para>
    /// **Persisted to `Data/mod-lock-plans.json`** so a restart does not wipe a plan the operator just built (P347b). The
    /// file is the interim home; the durable one is an account column, which is a schema change and a separate phase.
    /// </para>
    /// </remarks>
    public static class ModLockPlans
    {
        /// <summary>Highest plan row index: rows run **0..16, seventeen of them** (P355).</summary>
        /// <remarks>
        /// Retail's 306 B reply carries seventeen `SimCombatMythicInfo` rows: the first has **no index field at all**
        /// (protobuf default 0) and holds rules, then 1..16 follow. Row **0 is the "No Set Effects" card** — the one that
        /// covers attachments whose family carries no set effect (the muzzles, P350). Serving only 1..16 left the client
        /// with no row for that card: the tab would not switch and pressing Settings crashed the game, with no request
        /// reaching the server (the P354 freeze; this is its cause).
        /// </remarks>
        public const int RowCount = 16;

        /// <summary>Lowest plan row index: 0 = "No Set Effects".</summary>
        public const int FirstRow = 0;

        private static readonly object Gate = new();

        private static bool _loaded;

        internal sealed record Rule(uint[] StatIds, uint Count);

        private sealed class AccountPlan
        {
            /// <summary>
            /// The auto-lock switch, **on until the player turns it off**.
            /// </summary>
            /// <remarks>
            /// P534: retail's `SC_GetGunWeaponModLockPlan` carries `KJDFHNBFOMB = true` in every committed capture
            /// (306 B, five rule rows), so "on" is the state a player starts in. Ours defaulted to false, which meant a
            /// plan full of rules locked nothing until the player also found and flipped a separate switch — and this
            /// client never sends `11144` unless it is touched, so the dialogs sat at "rules assigned, no locks" with
            /// nothing in the log to say why.
            /// </remarks>
            public bool AutoLock = true;

            /// <summary>Whether the player has ever sent `11144` — a stored `autoLock: false` without this is our old default, not a choice.</summary>
            public bool AutoLockChosen;

            public readonly Dictionary<uint, Dictionary<uint, Rule>> Rows = [];
        }

        private static readonly ConcurrentDictionary<uint, AccountPlan> Plans = new();

        private static AccountPlan ForAccount(uint uid)
        {
            EnsureLoaded();
            return Plans.GetOrAdd(uid, _ => new AccountPlan());
        }

        private static string StorePath => Path.Combine(AppContext.BaseDirectory, "Data", "mod-lock-plans.json");

        /// <summary>
        /// The auto-lock switch. Off means a newly granted attachment is **not** locked; the rows only decide which ones
        /// would be if it were on.
        /// </summary>
        public static void SetAutoLock(uint uid, bool enabled)
        {
            AccountPlan plan = ForAccount(uid);
            lock (plan)
            {
                plan.AutoLock = enabled;
                plan.AutoLockChosen = true;
            }

            Save();
            Log.Information("ModLockPlan: uid {Uid} auto-lock = {State} (chosen by the client)", uid, enabled ? "on" : "off");
        }

        /// <summary>Whether this account has auto-lock on — **on unless the player turned it off** (P534).</summary>
        public static bool IsAutoLockOn(uint uid)
        {
            AccountPlan plan = ForAccount(uid);
            lock (plan) return plan.AutoLock;
        }

        /// <summary>Stores one rule and returns the row it belongs to, ready to echo back.</summary>
        public static SimCombatMythicInfo SetRule(uint uid, uint row, uint entry, IReadOnlyList<uint> statIds, uint count)
        {
            AccountPlan plan = ForAccount(uid);

            lock (plan)
            {
                if (!plan.Rows.TryGetValue(row, out Dictionary<uint, Rule>? entries))
                    plan.Rows[row] = entries = [];

                entries[entry] = new Rule([.. statIds], count);
            }

            Log.Information("ModLockPlan: uid {Uid} row {Row} entry {Entry} = attributes [{Stats}] x{Count}",
                uid, row, entry, string.Join(", ", statIds), count);

            Save();
            return RowInfo(plan, row);
        }

        /// <summary>Removes one rule and returns the row it belonged to, ready to echo back.</summary>
        public static SimCombatMythicInfo DeleteRule(uint uid, uint row, uint entry)
        {
            AccountPlan plan = ForAccount(uid);

            lock (plan)
            {
                if (plan.Rows.TryGetValue(row, out Dictionary<uint, Rule>? entries))
                    entries.Remove(entry);
            }

            Log.Information("ModLockPlan: uid {Uid} row {Row} entry {Entry} deleted", uid, row, entry);

            Save();
            return RowInfo(plan, row);
        }

        /// <summary>The whole plan, sixteen rows every time, with the switch in its flag.</summary>
        public static FJKJEJJPNLI Build(uint uid)
        {
            AccountPlan plan = ForAccount(uid);
            FJKJEJJPNLI reply = new();

            lock (plan)
            {
                reply.KJDFHNBFOMB = plan.AutoLock;

                for (uint row = FirstRow; row <= RowCount; row++)
                    reply.PMDFJCLFFPB.Add(RowInfo(plan, row));
            }

            return reply;
        }

        /// <summary>One row with its rules; a row with no rules is still present, as retail's reply has them.</summary>
        private static SimCombatMythicInfo RowInfo(AccountPlan plan, uint row)
        {
            SimCombatMythicInfo info = new() { BEFHELAINLN = row };

            lock (plan)
            {
                if (!plan.Rows.TryGetValue(row, out Dictionary<uint, Rule>? entries)) return info;

                foreach ((uint entry, Rule rule) in entries)
                {
                    info.LCPMEOFCFPB[entry] = new SimCombatMythicInfo.Types.DCDLLEBGAHH
                    {
                        CEAEBKMHDCJ = { rule.StatIds },
                        IFKCJEAGCFH = rule.Count,
                    };
                }
            }

            return info;
        }

        /// <summary>Rule count across all rows, for a one-line log when the plan is served.</summary>
        public static int RuleCount(uint uid)
        {
            AccountPlan plan = ForAccount(uid);

            lock (plan) return plan.Rows.Values.Sum(row => row.Count);
        }

        /// <summary>
        /// Whether a freshly rolled attachment matches the account's plan — the decision that decides its lock state.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **The plan is evaluated here, not in the client.** `GunWeaponMod.exp` (f6) is the lock state — every attachment
        /// this server granted with `exp = 1` rendered locked, and every one granted with `exp = 2` rendered unlocked,
        /// regardless of the plan or the switch (measured 2026-10-31: five plan shapes and both switch values changed
        /// nothing while `exp` was 2; the whole inventory was locked while `exp` was 1). Retail's own account splits 418
        /// `exp = 1` / 594 `exp = 2`, i.e. some pieces locked and most not — what a working auto-lock plan produces.
        /// </para>
        /// <para>
        /// Matching follows the operator's rule and the dialog's own fields: the **row is the attachment's mod power**
        /// (Burn Boost = 8), each rule lists **attribute ids**, and `count` is the dialog's "**Any N items**" — so a rule
        /// fires when at least `count` of its attributes are present on the roll.
        /// </para>
        /// </remarks>
        public static bool ShouldLock(uint uid, uint power, ulong roll)
        {
            AccountPlan plan = ForAccount(uid);

            lock (plan)
            {
                if (!plan.AutoLock) return false;
                if (!plan.Rows.TryGetValue(power, out Dictionary<uint, Rule>? entries)) return false;

                // A roll packs four 16-bit words, each `attribute << 8 | value` (P347 correction).
                Span<uint> attributes = stackalloc uint[4];
                int count = 0;
                for (int i = 0; i < 4; i++)
                {
                    ushort word = (ushort)((roll >> (16 * i)) & 0xFFFF);
                    if (word != 0) attributes[count++] = (uint)(word >> 8);
                }

                foreach (Rule rule in entries.Values)
                {
                    int matched = 0;
                    for (int i = 0; i < count; i++)
                        if (rule.StatIds.Contains(attributes[i])) matched++;

                    if (matched >= Math.Max(rule.Count, 1)) return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Reads the store once per process; a missing or unreadable file simply means "no plan yet".
        /// </summary>
        private static void EnsureLoaded()
        {
            if (_loaded) return;

            lock (Gate)
            {
                if (_loaded) return;
                _loaded = true;

                try
                {
                    if (!File.Exists(StorePath)) return;

                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(StorePath));
                    if (!doc.RootElement.TryGetProperty("accounts", out JsonElement accounts)) return;

                    foreach (JsonProperty account in accounts.EnumerateObject())
                    {
                        if (!uint.TryParse(account.Name, out uint uid)) continue;

                        AccountPlan plan = Plans.GetOrAdd(uid, _ => new AccountPlan());

                        // P534: `autoLockChosen` marks a switch the player actually set. A file written before it
                        // existed carries our old `autoLock: false` default, which is not a choice — such a plan loads
                        // with auto-lock on, matching retail's captured `KJDFHNBFOMB = true`.
                        plan.AutoLockChosen = account.Value.TryGetProperty("autoLockChosen", out JsonElement chosen)
                            && chosen.GetBoolean();
                        plan.AutoLock = !plan.AutoLockChosen
                            || (account.Value.TryGetProperty("autoLock", out JsonElement flag) && flag.GetBoolean());

                        if (account.Value.TryGetProperty("rows", out JsonElement rows))
                        {
                            foreach (JsonProperty row in rows.EnumerateObject())
                            {
                                if (!uint.TryParse(row.Name, out uint rowId)) continue;

                                Dictionary<uint, Rule> entries = [];
                                foreach (JsonProperty entry in row.Value.EnumerateObject())
                                {
                                    if (!uint.TryParse(entry.Name, out uint entryId)) continue;

                                    uint[] attributes =
                                        [.. entry.Value.GetProperty("stats").EnumerateArray().Select(v => v.GetUInt32())];
                                    uint count = entry.Value.GetProperty("count").GetUInt32();
                                    entries[entryId] = new Rule(attributes, count);
                                }

                                plan.Rows[rowId] = entries;
                            }
                        }

                        Log.Information("ModLockPlans: uid {Uid} loaded from {Path} - {Rows} row(s), auto-lock {State} ({Origin})",
                            uid, StorePath, plan.Rows.Count, plan.AutoLock ? "on" : "off",
                            plan.AutoLockChosen ? "player-set" : "default");
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "ModLockPlans: could not read {Path}; starting with an empty plan", StorePath);
                }
            }
        }

        /// <summary>Writes the whole store; it is tiny and edits are rare, so there is no diffing.</summary>
        private static void Save()
        {
            lock (Gate)
            {
                try
                {
                    Dictionary<string, object> accounts = [];
                    foreach ((uint uid, AccountPlan plan) in Plans)
                    {
                        Dictionary<string, object> rows = [];
                        lock (plan)
                        {
                            foreach ((uint row, Dictionary<uint, Rule> entries) in plan.Rows)
                            {
                                Dictionary<string, object> rules = [];
                                foreach ((uint entry, Rule rule) in entries)
                                    rules[entry.ToString()] = new { stats = rule.StatIds, count = rule.Count };

                                rows[row.ToString()] = rules;
                            }

                            accounts[uid.ToString()] = new
                            {
                                autoLock = plan.AutoLock,
                                autoLockChosen = plan.AutoLockChosen,
                                rows,
                            };
                        }
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
                    File.WriteAllText(StorePath, JsonSerializer.Serialize(new { accounts },
                        new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "ModLockPlans: could not write {Path}", StorePath);
                }
            }
        }
    }
}
