using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// Affinity ("love") gifts in the dormitory — `CS_LoveSendGift` (21801) → `SC_LoveSendGift` (21802).
    /// </summary>
    /// <remarks>
    /// <para>
    /// **Why this exists.** The Gift button was a spinner. The client sent
    /// `MsgCsLoveSendGift: { "gunId": 1060, "MLDDFFDLNHD": { "300005": 9 } }` and the generated base threw
    /// `NotImplementedException`, which the dispatcher swallows — nothing was answered (live session 2026-11-01, the
    /// first gift click). That click is the evidence that **this** message is the dorm's gift path: not
    /// `CS_DormSetLove` (11628, a bare `gun_id`) and not one of the `MsgCsDorm*` ids, which have no proto message in
    /// this build at all.
    /// </para>
    /// <para>
    /// **The numbers come from the client's own tables, not from a guess.** `LoveGiftData` is `itemId → exp`
    /// (`300005`, the Next-Gen Memory Stick, is 100; quality tiers 3/4/5 are 40/60/100) and `LoveLevelData.f2` is the
    /// exp needed to leave that level (L1 = 840, L2 = 2,800, L3 = 6,720, … L8 = 41,500; L9 is the cap). Nine sticks =
    /// 900 exp, exactly the `0+900/840` the panel previewed before the click.
    /// </para>
    /// <para>
    /// **Measured in game 2026-11-01: `JLHFICPMAEI` is the LEVEL.** The first implementation put the 900 exp
    /// *gained* in it and the affinity badge painted **090** on a doll whose stored level was 2 — so the field is the
    /// level, not a delta, and it must be the doll's new level. The exp bar (`0+900/840`) did **not** move when
    /// `JKGBIKEDACK` carried the new exp total (60), which points at the bar being driven by the doll record
    /// (`Gun.love.ABOJJOJODME`) rather than by this reply — the roster re-push is therefore the next lever, not another
    /// guess at this message. `FDKIHAPHHPD` is the same field name as `LoungeChatMessage.f3`, i.e. a third per-doll
    /// affinity value this server does not model; it is sent as zero (absent).
    /// </para>
    /// <para>
    /// **Deliberately not done here — one variable per test.** No `SC_Guns` roster re-push and no
    /// `SC_LoveLevelUpdate` (21805). If the bar does not move once this reply arrives, the roster push is the next
    /// lever; adding both now would make the result unattributable.
    /// </para>
    /// </remarks>
    public sealed class LoveHandler(
        ElmoSimulatorDbContext db,
        ITableService tableService) : LoveHandlerBase
    {
        public override void HandleLoveSendGift(CS_LoveSendGift request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;

            // Load through this handler's own context: the write below must be tracked, or SaveChanges writes nothing.
            GunEntity? gun = db.Guns.FirstOrDefault(candidate =>
                candidate.GunId == request.GunId && candidate.Account.Uid == uid);

            if (gun is null)
            {
                Log.Warning("LoveSendGift: uid {Uid} does not own doll {Doll}", uid, request.GunId);

                // Answer anyway — silence is a spinner on this client.
                connection.Send(new SC_LoveSendGift { GunId = request.GunId });
                return;
            }

            Dictionary<uint, LoveGiftData> giftExp = tableService.GetTable<LoveGiftData>()
                .Where(row => row.ABOJJOJODME > 0)
                .GroupBy(row => row.ItemId)
                .ToDictionary(group => group.Key, group => group.First());

            List<(uint ItemId, int Count)> charged = [];
            long gained = 0;

            foreach ((uint itemId, uint count) in request.MLDDFFDLNHD)
            {
                if (count == 0) continue;

                if (!giftExp.TryGetValue(itemId, out LoveGiftData? gift))
                {
                    Log.Warning("LoveSendGift: item {Item} is not an affinity gift (doll {Doll})",
                        itemId, request.GunId);

                    connection.Send(new SC_LoveSendGift { GunId = request.GunId });
                    return;
                }

                ItemEntity? stack = db.Items.FirstOrDefault(item =>
                    item.ItemId == itemId && item.Account.Uid == uid);

                if (stack is null || stack.Count < count)
                {
                    Log.Warning("LoveSendGift: uid {Uid} cannot pay {Count} x item {Item} (holds {Held})",
                        uid, count, itemId, stack?.Count ?? 0);

                    connection.Send(new SC_LoveSendGift { GunId = request.GunId });
                    return;
                }

                gained += (long)gift.ABOJJOJODME * count;
                charged.Add((itemId, (int)count));
            }

            if (gained == 0)
            {
                connection.Send(new SC_LoveSendGift { GunId = request.GunId });
                return;
            }

            // Charge first, then apply: a refused gift must never leave the stack short.
            List<SC_UpdateItem> updates = [];

            foreach ((uint itemId, int count) in charged)
            {
                ItemEntity stack = db.Items.First(item => item.ItemId == itemId && item.Account.Uid == uid);
                stack.Count -= count;

                int remaining = Math.Max(stack.Count, 0);
                if (stack.Count <= 0) db.Items.Remove(stack);

                updates.Add(new SC_UpdateItem { ItemId = itemId, ItemNum = remaining });
            }

            List<LoveLevelData> curve = tableService.GetTable<LoveLevelData>();
            uint maxLevel = curve.Count == 0 ? gun.LoveLevel : curve.Max(row => row.KFIAKLNJHMB);

            // `LoveExp` is CUMULATIVE in the stored value — the client renders `exp - need(level - 1)` over
            // `need(level) - need(level - 1)` (measured: level 2 / exp 60 painted `-780/1960`).
            uint previousLevel = gun.LoveLevel;
            long exp = gun.LoveExp + gained;
            uint level = 1;

            while (level < maxLevel)
            {
                LoveLevelData? row = curve.FirstOrDefault(candidate => candidate.KFIAKLNJHMB == level);

                if (row is null || row.ABOJJOJODME == 0 || exp < row.ABOJJOJODME) break;

                level++;
            }

            // Operator's rule (2026-11-01): a level's bar starts at ZERO — the overflow from the gift that levelled her
            // is not carried into the new level. Because the client renders `exp - need(level - 1)`, "zero" means
            // storing the new level's floor. Retail's behaviour here is **not measured** (no capture carries
            // 21801/21802); this is a deliberate decision, and flipping it back to carry-over is deleting this block.
            if (level > previousLevel && level > 1)
            {
                long floor = curve.FirstOrDefault(row => row.KFIAKLNJHMB == level - 1)?.ABOJJOJODME ?? 0;

                if (floor > 0 && exp > floor) exp = floor;
            }

            // Level rewards. `LoveLevelData.GPPLKONHPAM` is `map<itemId,count>` — the bundle the affinity panel draws
            // for that level (L2 Access Key, L3 Access Permission, L4 Precision Boost Chip, L5 Access Permission ×2,
            // L8 Collapse Piece ×300, L9 310002). Every level crossed by this gift pays its bundle. The panel's stat
            // lines are NOT items: they come from `LovePropertyGroupByGunIdData` → `PropertyData` and the client
            // resolves them from the doll's affinity level, which the roster push below updates.
            List<ItemData> itemTable = tableService.GetTable<ItemData>();

            for (uint step = previousLevel + 1; step <= level; step++)
            {
                LoveLevelData? row = curve.FirstOrDefault(candidate => candidate.KFIAKLNJHMB == step);
                if (row is null) continue;

                foreach ((uint itemId, uint count) in row.GPPLKONHPAM)
                {
                    if (itemId == 0 || count == 0) continue;

                    ItemEntity? stack = db.Items.FirstOrDefault(it =>
                        EF.Property<uint>(it, "AccountUid") == uid && it.ItemId == itemId);

                    if (stack is null)
                    {
                        stack = new ItemEntity
                        {
                            ItemId = itemId,
                            Count = (int)count,
                            Type = itemTable.FirstOrDefault(data => data.Id == itemId)?.Type ?? 0,
                        };

                        db.Items.Add(stack);
                        db.Entry(stack).Property("AccountUid").CurrentValue = uid;
                    }
                    else
                    {
                        long total = Math.Min((long)stack.Count + count, int.MaxValue);
                        stack.Count = (int)total;
                    }

                    updates.Add(new SC_UpdateItem { ItemId = itemId, ItemNum = stack.Count });

                    Log.Information("LoveSendGift: level {Level} reward {Count} x item {Item} for doll {Doll}",
                        step, count, itemId, request.GunId);
                }
            }

            gun.LoveExp = exp;
            gun.LoveLevel = level;
            db.SaveChanges();

            // `JLHFICPMAEI` is the LEVEL (measured: sending the 900 gained exp there painted a `090` badge on a
            // level-2 doll). The exp total rides the int64, matching `LoveExp` being a `long`.
            connection.Send(new SC_LoveSendGift
            {
                GunId = request.GunId,
                JLHFICPMAEI = level,
                FDKIHAPHHPD = 0,
                JKGBIKEDACK = exp,
            });

            foreach (SC_UpdateItem update in updates)
                connection.Send(update);

            // The panel renders the doll's own record (`Gun.love`): after a relog it painted the stored level and the
            // stored exp bar, so a live gift must re-send the roster or the bar stays stale until the next login.
            PushRoster(connection);

            Log.Information(
                "LoveSendGift: doll {Doll} +{Gained} exp [{Items}] -> level {Level}, exp {Exp} in band {Floor}..{Need}",
                request.GunId,
                gained,
                string.Join(",", charged.Select(entry => $"{entry.ItemId}x{entry.Count}")),
                level,
                exp,
                level <= 1 ? 0 : curve.FirstOrDefault(row => row.KFIAKLNJHMB == level - 1)?.ABOJJOJODME ?? 0,
                curve.FirstOrDefault(row => row.KFIAKLNJHMB == level)?.ABOJJOJODME ?? 0);
        }

        /// <summary>
        /// Forms the Covenant with the doll — `CS_LoveVow` (21806) → `SC_LoveVow` (21807).
        /// </summary>
        /// <remarks>
        /// The panel asks for two things: **Hold 1 Covenant Ring** (`ItemData` 300001, granted to the account by
        /// `AffinityDefaults.EnsureCovenantRing`) and **Reach Affinity Level 5** — satisfied for every doll here because
        /// the override caps them at 9. The server's state is the doll record: `Gun.love.f4` is the flag the client
        /// paints the hand ring and the 5 % endowment from, and `f5` the date that `SC_LoveVow` echoes. Idempotent — a
        /// second call keeps the original date, so an already-covenanted doll re-forms nothing.
        /// </remarks>
        public override void HandleLoveVow(CS_LoveVow request, Connection connection)
        {
            if (connection.Account is null) return;

            GunEntity? gun = db.Guns.FirstOrDefault(candidate =>
                candidate.GunId == request.GunId && candidate.Account.Uid == connection.Account.Uid);

            if (gun is null || gun.LoveLevel < AffinityDefaults.KeyLevel)
            {
                Log.Warning("LoveVow refused: uid {Uid} doll {Doll} level {Level}",
                    connection.Account.Uid, request.GunId, gun?.LoveLevel ?? 0);

                connection.Send(new SC_LoveVow { GunId = request.GunId });
                return;
            }

            if (AffinityDefaults.ApplyCovenant(gun)) db.SaveChanges();

            Log.Information("LoveVow: doll {Doll} covenanted at {Time}", gun.GunId, gun.CovenantTime);

            // The covenant is painted from the doll record (`f4`/`f5`), so the roster has to follow the reply.
            PushRoster(connection);

            connection.Send(new SC_LoveVow { GunId = gun.GunId, PCPEAMOJPCF = gun.CovenantTime });
        }

        /// <summary>Re-sends the account's whole roster, so a changed doll record repaints without a relog.</summary>
        /// <remarks>
        /// This exists because the affinity panel is **record-driven**: a relog painted the stored level and the stored
        /// exp bar, while the gift reply's own numbers moved only the level badge. The roster is the same message the
        /// talent path pushes after an activation, and the same one a gacha grant needs, so the pattern is established.
        /// </remarks>
        private void PushRoster(Connection connection)
        {
            if (connection.Account is null) return;

            SC_Guns roster = new();

            foreach (GunEntity entity in db.Guns
                         .Where(candidate => candidate.Account.Uid == connection.Account.Uid)
                         .ToList())
            {
                roster.Guns.Add(entity.ToProtoGunCharacter(tableService));
            }

            connection.Send(roster);
        }
    }
}
