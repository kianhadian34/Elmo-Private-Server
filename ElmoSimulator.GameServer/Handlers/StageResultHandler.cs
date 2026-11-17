using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Services;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The end-of-battle messages. <c>CS_StageResult</c> used to be dropped ("No handler for MsgCsStageResult"),
    /// which made the client retry it every ~13 ms for several seconds (`WeakNet … 10310`) and then sit on a
    /// network-wait dialog — a finished battle never resolved (P164).
    /// </summary>
    /// <remarks>
    /// Since P301 a win does three things, because doing only the first left a cleared stage showing as
    /// incomplete in the UI:
    /// <list type="number">
    /// <item>persist the clear (<see cref="IStageRecordService.RecordClear"/>),</item>
    /// <item>report progress in the reply — <c>old_ccs</c> → <c>new_ccs</c>, which the result screen and the stage
    /// list read to distinguish "cleared" from "complete",</item>
    /// <item>push <c>SC_StageRecordUpdate</c> for the affected <c>type</c> so the list updates without a relog.</item>
    /// </list>
    /// <para>
    /// **`complete_challenges` is a bit mask of objectives, not a counter** (P302, measured): bit 0 = "achieve
    /// victory", bit 1 = "all deployed units survive", bit 2 = "win within 4 turns"; `7` is a full clear and is the
    /// value every record in the old hardcoded payloads carried. Proven by setting the field directly and reading
    /// the objective panel: `1` → 1 tick, `3` → ticks 1 and 2, `5` → ticks 1 and **3** with the middle grey.
    /// <para>
    /// The client does not report what it achieved — `stageProgress` appears zero times in every captured log, and
    /// `CS_StageResult` for the observed story stages carried only `battleResult`, `ivd`, `stageCount` and two
    /// version strings. So the award is a **policy**, kept in <see cref="ObjectivesAwardedOnWin"/>, not an
    /// observation: a win currently records full credit (bit 0 | bit 1 | bit 2), matching how retail's own records
    /// looked. Change that constant the moment we can derive the objectives from battle state (turns used,
    /// surviving units) — until then a player who lost a unit still gets the "all survive" tick.
    /// </para>
    /// </remarks>
    public sealed class StageResultHandler(
        IStageRecordService stageRecords,
        ITableService tableService,
        IItemService itemService,
        IInventoryService inventoryService,
        IWeaponModService weaponModService) : StageResultHandlerBase
    {
        /// <summary>Objective bit 0 — "achieve victory"; set by any win.</summary>
        private const uint ObjectiveVictory = 1;

        /// <summary>
        /// Objectives credited for a win. **Policy, not measurement** — see the class remarks. `7` = all three,
        /// which is what every cleared record in the pre-P296 constants carried.
        /// </summary>
        private const uint ObjectivesAwardedOnWin = 7;


        public override void HandleStageResult(CS_StageResult request, Connection connection)
        {
            if (connection.Account is null) return;

            StageSession.Last.TryGetValue(connection, out StageSession.Battle battle);

            uint stageId = battle.StageId;
            uint oldCcs = 0;
            uint newCcs = 0;
            List<UserDropCache> firstDrop = [];
            StageTotalDrop? targetStudyDrops = null;

            // Only a win records progress (BattleResult_Win = 1); a loss or an exit must not mark a stage cleared.
            if (stageId != 0 && request.BattleResult == BattleResult.Win)
            {
                oldCcs = stageRecords.GetForStage(connection.Account.Uid, stageId)?.CompleteChallenges ?? 0;

                // Bits are OR-ed, never incremented: 1 -> 2 would untick "victory" if this were a count.
                newCcs = oldCcs | ObjectivesAwardedOnWin | ObjectiveVictory;

                StageRecordEntity row = stageRecords.RecordClear(connection.Account.Uid, stageId,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), newCcs, false, 0, false, 0, false);

                Log.Information("StageRecord: uid {Uid} stage {Stage} recorded as cleared (objectives {Old} -> {New})",
                    connection.Account.Uid, stageId, oldCcs, newCcs);

                PushRecordUpdate(connection, stageId, row);

                // Target Study / SimCombat missions drop attachments; every other stage drops nothing here.
                // Guarded for the same reason as the first-clear reward below: a throw here suppresses the reply and
                // the client never leaves the battle (measured twice — a null message field, then a locale table).
                if (StageRecordUniverses.TypeFor(stageId) == 41)
                {
                    try
                    {
                        targetStudyDrops = BuildTargetStudyDrops(connection, stageId);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "StageResult: Target Study drop list for stage {Stage} failed; replying without it", stageId);
                    }
                }

                // The first-clear reward, which this server used to neither grant nor report (P333). Guarded: a
                // table failure here must never stop the reply — a handler that throws leaves the client on the
                // battle screen forever (measured: `StageData.bytes` in a locale directory threw
                // FileNotFoundException after the clear was recorded, and the stage never ended).
                if (oldCcs == 0)
                {
                    try
                    {
                        firstDrop = GrantFirstReward(connection, stageId);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "StageResult: first-clear reward for stage {Stage} failed; replying without it", stageId);
                    }
                }
            }

            Log.Information("StageResult: uid {Uid} stage {Stage} -> {Result} (first_drop {Drops}, package {Package})",
                connection.Account.Uid, stageId, request.BattleResult,
                string.Join(",", firstDrop.Select(drop => $"{drop.ItemId}x{drop.ItemNum}")),
                targetStudyDrops?.Drop.DropCache.Count ?? 0);

            connection.Send(new SC_StageResult
            {
                StageId = stageId,
                BattleResult = request.BattleResult,
                OldCcs = oldCcs,
                NewCcs = newCcs,
                FirstDrop = { firstDrop },
                // Retail always carries this object, empty when the stage dropped nothing in the normal table:
                // `1a 00` on the wire (steam3.0-5388-battle.pcap, stages 34305 and 34343). Omitting it is a shape
                // difference, and the result screen has nothing to lay out.
                Drops = targetStudyDrops ?? new StageTotalDrop { Drop = new StageDrop() },
            });
        }

        /// <summary>
        /// The Target Study drop list, built the way retail's own result payload is built (P334).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Decoded from `tools/captures/steam3.0-target-study-clear.pcap` (mission VIII, 100 % coverage): the whole
        /// screen comes from `drops.drop.drop_cache_`, whose `drop_type 2` (DropPackage) group holds 16 attachment
        /// entries on that mission — `{item_id, item_num 1, relate = &lt;WeaponMod id&gt;}` — plus one ordinary item
        /// `300003`. `drop_type 7` is sent empty. Retail's group also carries `{item_id, item_num 1, tran_items
        /// {8307: n}}` rows (the "auto-dismantled into Focusing Crystal Cluster" line); this server stopped emitting
        /// them in P342, because the identity that produced them was the definition id alone and `8307` was never
        /// actually granted.
        /// </para>
        /// <para>
        /// Each kept attachment is created **here** and announced with `SC_NewGunWeaponMod` (11062) before the result,
        /// exactly as retail does; `relate` then points at a mod the client already knows. `20066` becomes a receipt
        /// (see <see cref="SimCombatHandler"/>) instead of the grant path it used to be, which is what left the result
        /// screen with no tiles and the mods arriving a login later.
        /// </para>
        /// <para>
        /// **Not modelled, deliberately:** retail's other two groups — gold ×945 / Combat Report ×1140 under
        /// `drop_type 9`, and item 200 ×30 under `drop_type 1`. Their amounts vary per mission and no table for them has
        /// been decoded, so they are left out rather than guessed; `16` entries is likewise an observation on mission
        /// VIII, not a rule.
        /// </para>
        /// </remarks>
        /// <summary>
        /// One clear's drop package. The shape lives in <see cref="TargetStudyDropBuilder"/> so the Auto Mode raid path
        /// (`RaidHandler`) and a single clear cannot drift apart (P338).
        /// </summary>
        private StageTotalDrop BuildTargetStudyDrops(Connection connection, uint stageId) =>
            TargetStudyDropBuilder.Build(connection, weaponModService, stageId, 1);

        private List<UserDropCache> GrantFirstReward(Connection connection, uint stageId)
        {
            List<UserDropCache> granted = [];

            StageData? row = tableService.GetTable<StageData>().FirstOrDefault(stage => stage.Id == stageId);
            if (row is null || row.FirstReward.Count == 0) return granted;

            foreach (KeyValuePair<uint, uint> entry in row.FirstReward)
            {
                if (entry.Value == 0) continue;

                ItemGrant.Add(inventoryService, itemService, connection.Account!.Uid, entry.Key, (int)entry.Value);
                granted.Add(new UserDropCache
                {
                    ItemId = entry.Key,
                    ItemNum = entry.Value,
                    CIPFHAHNMBM = FMMNODBGEJC.StageOther,
                });

                Log.Information("StageResult: first clear of stage {Stage} paid {Count} x item {Item}",
                    stageId, entry.Value, entry.Key);
            }

            RefreshItems(connection);
            return granted;
        }

        /// <summary>Re-sends the whole item list, the way the Target Study grant does, so currency moves on screen.</summary>
        private void RefreshItems(Connection connection)
        {
            if (connection.Account is null) return;

            ItemEntity[] items = inventoryService.GetPlayerInventory<ItemEntity>(connection.Account.Uid);
            if (items.Length == 0) return;

            SC_Items refresh = new();
            foreach (ItemEntity item in items) refresh.Items[item.ItemId] = item.Count;
            connection.SendAutoEncrypted(refresh);
        }

        /// <summary>
        /// Tells the client which record list changed, so the stage screen reflects the clear immediately.
        /// Skipped when the stage belongs to no known <c>type</c> (the client would have no list to update).
        /// </summary>
        private static void PushRecordUpdate(Connection connection, uint stageId, StageRecordEntity row)
        {
            int type = StageRecordUniverses.TypeFor(stageId);
            if (type == 0)
            {
                Log.Warning("StageRecordUpdate: stage {Stage} belongs to no known type; no push sent", stageId);
                return;
            }

            connection.Send(new SC_StageRecordUpdate
            {
                Type = type,
                Record = new StageRecord
                {
                    StageId = row.StageId,
                    FirstPassTime = row.FirstPassTime,
                    CompleteChallenges = row.CompleteChallenges,
                    NOAHEPNBHPG = row.NOAHEPNBHPG,
                    HKEGGELDDEP = row.HKEGGELDDEP,
                    MCDNPPCAFOK = row.MCDNPPCAFOK,
                    BEGDAIAHIBG = row.BEGDAIAHIBG,
                    CKEMELBKBNE = row.CKEMELBKBNE,
                },
            });

            Log.Information("StageRecordUpdate: type {Type} stage {Stage} pushed (objectives {Ccs})",
                type, stageId, row.CompleteChallenges);
        }

        public override void HandleStageResultNext(CS_StageResultNext request, Connection connection)
        {
            if (connection.Account is null) return;

            connection.Send(new SC_StageResultNext());
        }

        public override void HandleStageResultConfirm(CS_StageResultConfirm request, Connection connection)
        {
            if (connection.Account is null) return;

            connection.Send(new SC_StageResultConfirm());
        }
    }
}
