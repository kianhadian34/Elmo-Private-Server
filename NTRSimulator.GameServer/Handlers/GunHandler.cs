using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Protocol;
using NTRSimulator.Database.Entities;
using Microsoft.EntityFrameworkCore;
using NTRSimulator.Database.Core;
using NTRSimulator.GameServer.Extensions;
using NTRSimulator.GameServer.Services;
using NTRSimulator.PcapParser;
using NTRSimulator.Common.Table;
using Serilog;
using System;
using System.Linq;

namespace NTRSimulator.GameServer.Handlers
{
    public sealed class GunHandler(
        IInventoryService inventoryService,
        NTRSimulatorDbContext db,
        ITableService tableService) : GunHandlerBase
    {
        /// <summary>
        /// Combat Report — the item that pays for doll level-ups ("Can be used to upgrade Dolls").
        /// </summary>
        private const uint DollExpItemId = 25;

        public override void HandleGuns(CS_Guns request, Connection connection)
        {
            if (connection.Account == null) return;

            SC_Guns scGuns = new SC_Guns();

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                scGuns.Guns.Add(gun.ToProtoGunCharacter(tableService));
            }

            //uint[] chars = new uint[] { 1017, 1024, 1001, 1008 };
            //uint[] chars = new uint[] { 1032, 1063 };
            //scGuns.Guns.Add(CreateNewGunCharacter(1032, 20));
            //scGuns.Guns.Add(CreateNewGunCharacter(1063, 20));

            // Diagnostic: the refitting room drops a doll after a scene change, so every roster we
            // send is logged with its ids. Comparing the last response that still contained a doll
            // against the first that did not tells us whether the eviction is server- or client-side.
            Log.Information("Guns: uid {Uid} roster {Count} [{Ids}]",
                connection.Account.Uid,
                scGuns.Guns.Count,
                string.Join(",", scGuns.Guns.Select(g => g.Id)));

            connection.SendAutoEncrypted(scGuns);
        }

        /// <summary>Neural Fortification cap (V6) and archives required per level.</summary>
        private const uint MaxGrade = 6;
        private const int ArchivesPerLevel = 30;

        /// <summary>Archive ("core item") for a doll, from GunData.CoreItemId rather than a formula.</summary>
        private uint ArchiveItemId(uint dollId) =>
            GachaRules.ArchiveItemId(dollId,
                tableService.GetTable<GunData>().FirstOrDefault(d => d.Id == dollId)?.CoreItemId ?? 0);

        /// <summary>
        /// Pushes absolute item counts to the client.
        /// </summary>
        /// <remarks>
        /// <c>SC_GunUpgrade</c> carries the new grade and nothing else, so the archive count the client
        /// renders never moved: a player with 150 archives who fortified five times saw "150/30" forever
        /// while the server had already spent all of them, and every further Fortify click was refused
        /// against a number that was invisible to them. Observed live as "the archives are never spent".
        ///
        /// The client *merges* this map: a key it does not receive keeps whatever value it already had, so
        /// an item spent down to zero must be sent explicitly as 0. Its row is deleted at that point, which
        /// is why building the map from inventory alone left the panel showing "30/30" on a doll whose
        /// archives were gone — the Phaetusa case looked fixed only because 30 archives were left over.
        /// </remarks>
        private void SendItemCounts(Connection connection, uint uid, uint consumedItemId = 0)
        {
            SC_Items items = new();
            foreach (ItemEntity item in inventoryService.GetPlayerInventory<ItemEntity>(uid))
                items.Items[item.ItemId] = item.Count;

            if (consumedItemId != 0 && !items.Items.ContainsKey(consumedItemId))
                items.Items[consumedItemId] = 0;

            connection.Send(items);
        }

        public override void HandleGunUpgrade(CS_GunUpgrade request, Connection connection)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(g => g.GunId == request.GunId);

            if (gun is null)
            {
                Log.Warning("GunUpgrade: uid {Uid} has no doll {Doll}", uid, request.GunId);
                return;
            }

            uint archiveId = ArchiveItemId(gun.GunId);
            ItemEntity? archives = db.Items.FirstOrDefault(i =>
                EF.Property<uint>(i, "AccountUid") == uid && i.ItemId == archiveId);

            if (gun.Grade >= MaxGrade || archives is null || archives.Count < ArchivesPerLevel)
            {
                // Reject by echoing the current state: the client re-renders the level it already has.
                Log.Information("GunUpgrade refused: doll {Doll} grade {Grade}, archives {Have}/{Need}",
                    gun.GunId, gun.Grade, archives?.Count ?? 0, ArchivesPerLevel);
                connection.Send(new SC_GunUpgrade { GunId = gun.GunId, Grade = gun.Grade });
                SendItemCounts(connection, uid, archiveId);
                return;
            }

            archives.Count -= ArchivesPerLevel;
            if (archives.Count <= 0) db.Items.Remove(archives);

            gun.Grade += 1;
            db.SaveChanges();

            Log.Information("GunUpgrade: doll {Doll} -> grade {Grade} (spent {Count} archives {Archive})",
                gun.GunId, gun.Grade, ArchivesPerLevel, archiveId);

            connection.Send(new SC_GunUpgrade { GunId = gun.GunId, Grade = gun.Grade });
            SendItemCounts(connection, uid, archiveId);
        }

        /// <summary>
        /// The base class left this unimplemented, so a click on "level up" reached a NotImplementedException and
        /// the client appeared to do nothing.
        /// </summary>
        /// <remarks>
        /// The client sends only <c>{ gunId, level }</c> — no item and no exp — so the server derives the price and
        /// reports the resulting exp. It used to apply the level for free and echo back a stale <c>exp</c>: with
        /// <c>exp = 120</c> stored on a level-2 doll whose next level needs 2, the client computed
        /// <c>2 - 120 = -118</c> and printed the cost as "9999999/-118" (observed 2026-10-28).
        ///
        /// `Gun.exp` is progress *within* the current level, and `GunLevelExpData[level].Exp` is what that level
        /// needs: the requirement for level 3 is 2. The price of a level-up is therefore
        /// <c>required(target) - exp</c>, paid in Combat Reports (item 25, "Can be used to upgrade Dolls"), and exp
        /// resets to 0 at the new level.
        /// </remarks>
        public override void HandleGunLevelUp(CS_GunLevelUp request, Connection connection)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(g => g.GunId == request.GunId);

            if (gun is null)
            {
                Log.Warning("GunLevelUp: uid {Uid} has no doll {Doll}", uid, request.GunId);
                return;
            }

            // The cap comes from the doll's expansion tier, not the table maximum: 20 at tier 1, +10 per tier.
            uint maxLevel = LevelCapForClass(gun.GunClass);
            uint target = request.Level == 0 ? (uint)gun.Level + 1 : request.Level;

            if (target <= (uint)gun.Level || target > maxLevel)
            {
                // Echo the current state so the client re-renders what it already has.
                Log.Information("GunLevelUp refused: doll {Doll} level {Level}, requested {Target} (max {Max})",
                    gun.GunId, gun.Level, target, maxLevel);
                connection.Send(new SC_GunLevelUp
                {
                    GunId = gun.GunId,
                    Level = (uint)gun.Level,
                    Exp = gun.Exp,
                });
                return;
            }

            // ---- charge the level-up ----
            // The client can jump several levels in one request (its "max" action sent 20 -> 30, 30 -> 40, ...),
            // so the price is the sum of every level in the range, not just the target's requirement. Charging only
            // `table[target]` let a 20 -> 60 doll through for 70,630 reports instead of 570,465 (observed 2026-10-28).
            Dictionary<uint, uint> curve = tableService.GetTable<GunLevelExpData>()
                .ToDictionary(row => row.Level, row => row.Exp);

            long required = 0;
            for (uint level = (uint)gun.Level + 1; level <= target; level++)
                required += curve.TryGetValue(level, out uint cost) ? cost : 0;

            long owed = required - gun.Exp;
            if (owed < 0) owed = 0;

            if (owed > 0)
            {
                ItemEntity? reports = inventoryService.GetPlayerInventory<ItemEntity>(uid)
                    .FirstOrDefault(item => item.ItemId == DollExpItemId);

                int held = reports?.Count ?? 0;

                if (held < owed)
                {
                    Log.Information(
                        "GunLevelUp refused: doll {Doll} -> level {Level} needs {Need} x item {Item}, has {Have}",
                        gun.GunId, target, owed, DollExpItemId, held);

                    // Answer with the untouched state so the client stops waiting and shows the real numbers.
                    connection.Send(new SC_GunLevelUp
                    {
                        GunId = gun.GunId,
                        Level = (uint)gun.Level,
                        Exp = gun.Exp,
                    });
                    return;
                }

                reports!.Count -= (int)owed;
                if (reports.Count <= 0) db.Items.Remove(reports);

                Log.Information("GunLevelUp: doll {Doll} -> level {Level} cost {Cost} x item {Item}",
                    gun.GunId, target, owed, DollExpItemId);
            }

            gun.Level = (int)target;
            gun.Exp = 0;
            db.SaveChanges();
            Log.Information("GunLevelUp: doll {Doll} -> level {Level}", gun.GunId, gun.Level);

            connection.Send(new SC_GunLevelUp
            {
                GunId = gun.GunId,
                Level = (uint)gun.Level,
                Exp = gun.Exp,
            });
        }

        /// <summary>Highest level present in the client's own level table (60 in this build).</summary>
        private uint MaxGunLevel()
        {
            try
            {
                uint max = 0;
                foreach (NTRSimulator.Common.Table.GunLevelExpData row in tableService.GetTable<NTRSimulator.Common.Table.GunLevelExpData>())
                {
                    if (row.Level > max) max = row.Level;
                }

                return max == 0 ? 60u : max;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "GunLevelUp: level table unavailable, assuming 60");
                return 60;
            }
        }

        /// <summary>
        /// Neural Expansion ("Expand"). Unimplemented in the base class, so the button hung on a server error.
        /// <c>gun_class</c> is the expansion tier: tier 1 caps the doll at level 20, and each further tier raises
        /// the cap by 10 (the client's own screen says "Raises Maximum Level To 30"). Costs are not charged.
        /// </summary>
        public override void HandleGunClassUpdate(CS_GunClassUpdate request, Connection connection)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(candidate => candidate.GunId == request.GunId);

            if (gun is null)
            {
                Log.Warning("GunClassUpdate: uid {Uid} has no doll {Doll}", uid, request.GunId);
                return;
            }

            if (gun.GunClass < MaxGunClass)
            {
                uint cap = LevelCapForClass(gun.GunClass);

                // ---- expansion must be earned: max out the current cap, then pay the class's own cost ----
                // The client's Expand panel prices itself from GunClassData[ClassLevel = current class], e.g. the
                // class-1 row is gold 1,000 + 8328 x4 and the class-2 row is gold 2,000 + 8328 x6 + 8329 x8.
                // All 62 GunClassGroupId groups carry identical costs per class, so no group mapping is needed.
                if ((uint)gun.Level < cap)
                {
                    Log.Information("GunClassUpdate refused: doll {Doll} is level {Level}, needs {Cap} to expand",
                        gun.GunId, gun.Level, cap);
                    connection.Send(new SC_GunClassUpdate { GunId = gun.GunId, GunClass = gun.GunClass });
                    return;
                }

                GunClassData? classRow = tableService.GetTable<GunClassData>()
                    .FirstOrDefault(row => row.ClassLevel == gun.GunClass);

                if (classRow is not null && classRow.ItemCost.Count > 0)
                {
                    List<ItemEntity> items = inventoryService.GetPlayerInventory<ItemEntity>(uid).ToList();

                    foreach (KeyValuePair<uint, uint> entry in classRow.ItemCost)
                    {
                        int held = items.FirstOrDefault(item => item.ItemId == entry.Key)?.Count ?? 0;

                        if (held < entry.Value)
                        {
                            Log.Information(
                                "GunClassUpdate refused: doll {Doll} class {Class} needs {Need} x item {Item}, has {Have}",
                                gun.GunId, gun.GunClass, entry.Value, entry.Key, held);
                            connection.Send(new SC_GunClassUpdate { GunId = gun.GunId, GunClass = gun.GunClass });
                            return;
                        }
                    }

                    foreach (KeyValuePair<uint, uint> entry in classRow.ItemCost)
                    {
                        ItemEntity held = items.First(item => item.ItemId == entry.Key);
                        held.Count -= (int)entry.Value;
                        if (held.Count <= 0) db.Items.Remove(held);

                        Log.Information("GunClassUpdate: doll {Doll} class {Class} paid {Count} x item {Item}",
                            gun.GunId, gun.GunClass, entry.Value, entry.Key);
                    }
                }

                gun.GunClass += 1;
                db.SaveChanges();
                Log.Information("GunClassUpdate: doll {Doll} expanded to class {Class} (level cap {Cap})",
                    gun.GunId, gun.GunClass, LevelCapForClass(gun.GunClass));
            }
            else
            {
                Log.Information("GunClassUpdate refused: doll {Doll} already at max class {Class}",
                    gun.GunId, gun.GunClass);
            }

            connection.Send(new SC_GunClassUpdate { GunId = gun.GunId, GunClass = gun.GunClass });

        }

        /// <summary>
        /// The Neural Helix "Claim" button sends this, and the base class threw NotImplementedException, which left
        /// the client spinning on the server. The reply carries the doll's public talent skill item id;
        /// TalentKeyData lists those per doll, with TalentKeyType 3 being the fixed key (Phaetusa 1060 -> 921060).
        /// </summary>
        public override void HandleGetGunPublicSkillItem(CS_GetGunPublicSkillItem request, Connection connection)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(candidate => candidate.GunId == request.GunId);

            if (gun is null)
            {
                Log.Warning("GetGunPublicSkillItem: uid {Uid} has no doll {Doll}", uid, request.GunId);
                return;
            }

            uint skill = tableService.GetTable<TalentKeyData>()
                .Where(key => key.GunId.Contains(gun.GunId))
                .OrderByDescending(key => key.TalentKeyType == 3)
                .Select(key => key.TalentKeyId)
                .FirstOrDefault();

            if (skill == 0)
            {
                Log.Warning("GetGunPublicSkillItem: no talent key for doll {Doll}", gun.GunId);
                return;
            }

            if (!gun.IsGetPublicTalentSkillItem)
            {
                gun.IsGetPublicTalentSkillItem = true;
                db.SaveChanges();
            }

            Log.Information("GetGunPublicSkillItem: doll {Doll} -> public talent skill {Skill}", gun.GunId, skill);

            connection.Send(new SC_GetGunPublicSkillItem { GunId = gun.GunId, PublicTalentSkill = skill });
        }

        /// <summary>
        /// The Neural Helix "Activate Node" button. The client sends CS_GunTalentLvUp { talentId, groupId } where
        /// talentId is the doll's gun id and groupId is a SquadTalentGroupData.PointId (Groza 1017 -> 1005001001).
        /// The node's unlocked state lives in Gun.TalentTree, keyed by that point id, so the reply echoes the node
        /// with level 1. Material costs are not charged.
        /// </summary>
        /// <summary>
        /// Confirms the materials an activation consumed, in the two channels retail uses: the currency goes out
        /// in <c>SC_ResourceUpdate</c> and every other stack in its own <c>SC_UpdateItem</c>.
        /// </summary>
        /// <remarks>
        /// Shape taken from the only captured retail activation (`steam7`, Krolik's root, seq 375): the reply
        /// <c>11117</c> is followed by <c>11202 { 2: newGold }</c> and <c>11212 { 9006, 398 }</c>. Without them the
        /// client never learns the charge happened — the panel keeps showing the pre-charge counts — and the
        /// Helix tree does not repaint the node it just activated. See `docs/neural-helix.md` §12.
        ///
        /// A stack that was spent to zero is sent as an explicit `0`, not omitted.
        /// </remarks>
        private static void PushTalentCost(Connection connection, IEnumerable<KeyValuePair<uint, uint>> cost, List<ItemEntity> items)
        {
            SC_ResourceUpdate resources = new();

            foreach (KeyValuePair<uint, uint> entry in cost)
            {
                ItemEntity? held = items.FirstOrDefault(item => item.ItemId == entry.Key);
                uint remaining = (uint)Math.Max(held?.Count ?? 0, 0);

                if (entry.Key == GoldItemId)
                {
                    resources.ResourceEx[entry.Key] = (int)remaining;
                    continue;
                }

                connection.Send(new SC_UpdateItem { ItemId = entry.Key, ItemNum = (int)remaining });
            }

            if (resources.ResourceEx.Count > 0)
            {
                connection.Send(resources);
            }
        }

        /// <summary>Sardis Gold (`Items.ItemId` 2) — the stack retail reports through `SC_ResourceUpdate`.</summary>
        private const uint GoldItemId = 2;

        /// <summary>
        /// Answers a rejected activation so the client's loading spinner stops.
        /// </summary>
        /// <remarks>
        /// Field 5 is **not** a level and **not** a node id — it is the doll's whole activation mask, the same
        /// value `Gun.DKKBDFJPOOA` carries, and the client *replaces* its state with it (see the note on the
        /// success path). So a refusal sends the mask unchanged: no bit is newly set, nothing is granted, and the
        /// tree does not collapse the way an empty list makes it.
        /// </remarks>
        private void RefuseTalentActivation(Connection connection, CS_GunTalentLvUp request, GunEntity gun, string reason)
        {
            Log.Information("GunTalentLvUp refused: {Reason}", reason);

            connection.Send(new SC_GunTalentLvUp
            {
                TalentId = request.TalentId,
                GroupId = request.GroupId,
                Level = 0,
                FKOIBNPGCME = { DollTalentMask.Build(tableService, gun) },
            });
        }

        public override void HandleGunTalentLvUp(CS_GunTalentLvUp request, Connection connection)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(candidate => candidate.GunId == request.TalentId);

            if (gun is null)
            {
                Log.Warning("GunTalentLvUp: uid {Uid} has no doll {Doll}", uid, request.TalentId);
                return;
            }

            ulong pointId = request.GroupId;
            if (pointId == 0)
            {
                Log.Warning("GunTalentLvUp: doll {Doll} sent point id 0", gun.GunId);
                return;
            }

            // ---- validation step 1: the node must exist, belong to this doll's tree, and be paid for ----
            // Until now any node id the client sent was stored as activated, which is why activating node
            // 1005001001 handed out two Fixed Keys for free: the client grants them from the activated node, and
            // nothing on the server had been spent or checked.
            SquadTalentGroupData? node = tableService.GetTable<SquadTalentGroupData>()
                .FirstOrDefault(row => row.PointId == (uint)pointId);

            if (node is null)
            {
                RefuseTalentActivation(connection, request, gun, $"doll {gun.GunId} asked for unknown node {pointId}");
                return;
            }

            SquadTalentGunData? talentGun = tableService.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is not null)
            {
                HashSet<uint> treeGroups = tableService.GetTable<SquadTalentTreeData>()
                    .Where(row => row.SquadTalentTreeId == talentGun.SquadTalentTreeId)
                    .Select(row => row.SquadTalentTreeGroupId)
                    .ToHashSet();

                if (!treeGroups.Contains(node.SquadTalentTreeGroup))
                {
                    RefuseTalentActivation(connection, request, gun,
                        $"doll {gun.GunId} node {pointId} is not in tree {talentGun.SquadTalentTreeId}");
                    return;
                }
            }

            if (gun.TalentTree.TryGetValue(pointId, out uint already) && already > 0)
            {
                // Idempotent: the node is already active, so answer as a success rather than staying silent.
                // A silent refusal leaves the client's loading spinner up forever (observed 2026-10-28 when
                // clicking 1-02 a second time).
                Log.Information("GunTalentLvUp: doll {Doll} node {Point} already active", gun.GunId, pointId);

                connection.Send(new SC_GunTalentLvUp
                {
                    TalentId = request.TalentId,
                    GroupId = request.GroupId,
                    // Field 5 is the doll's activation mask (see the success-path note). Re-sending it unchanged is
                    // the truthful answer for an idempotent click and cannot pay rewards, because no bit is new.
                    FKOIBNPGCME = { DollTalentMask.Build(tableService, gun) },
                });

                return;
            }

            // ---- validation step 2: a node with an UnlockCondition must follow an earlier node in the tree ----
            // The condition ids (401702, 401703, ... 401710) do not resolve to any definition table — they collide
            // with unrelated row ids all over the database, so they live in a client-side id space. What the data
            // does show is the shape: every node carrying one sits after another group in the same tree, and the
            // root node (the one that grants the Fixed Keys) carries none. So the rule enforced here is the chain:
            // a conditioned node needs at least one active node in an earlier group of the same tree.
            // NOTE: this is inferred from the table shape, not decoded from the id. The level component the client
            // prints ("Doll reaches level N") is not represented in these ids and is still unaccounted for.
            if (node.UnlockCondition != 0)
            {
                // The condition is satisfied by this server when it is one we publish for the doll in the
                // SC_CountSection achievement map — that is what tells the client the node is unlocked, so the
                // server must agree or the two deadlock. Previously this required "at least one active node in an
                // earlier group", which made a ROOT node with a condition (Lewis 1047001001 / 406401) permanently
                // unactivatable: the client offered it and the server always refused.
                Dictionary<uint, SortedSet<uint>> published = DollConditionCounters.ConditionsByDoll(tableService);

                bool conditionIsPublished = published.TryGetValue(gun.GunId, out SortedSet<uint>? dollConditions)
                    && dollConditions.Contains(node.UnlockCondition);

                if (!conditionIsPublished)
                {
                    RefuseTalentActivation(connection, request, gun,
                        $"doll {gun.GunId} node {pointId}: condition {node.UnlockCondition} is not published for this doll");
                    return;
                }
            }

            List<ItemEntity> items = inventoryService.GetPlayerInventory<ItemEntity>(uid).ToList();

            foreach (KeyValuePair<uint, uint> entry in node.Cost)
            {
                ItemEntity? held = items.FirstOrDefault(item => item.ItemId == entry.Key);
                int have = held?.Count ?? 0;

                if (have < entry.Value)
                {
                    // No reply on purpose: the client only marks a node activated from FKOIBNPGCME, so refusing
                    // here leaves the node untouched instead of granting it for free.
                    RefuseTalentActivation(connection, request, gun,
                        $"doll {gun.GunId} node {pointId}: needs {entry.Value} x item {entry.Key}, has {have}");
                    return;
                }
            }

            foreach (KeyValuePair<uint, uint> entry in node.Cost)
            {
                ItemEntity held = items.First(item => item.ItemId == entry.Key);
                held.Count -= (int)entry.Value;
                if (held.Count <= 0) db.Items.Remove(held);
            }

            uint level = gun.TalentTree.TryGetValue(pointId, out uint existing) && existing > 0 ? existing : 1;

            // `TalentTree` is a Dictionary persisted as a JSON column through a value converter. EF tracks the
            // property, not the dictionary's contents, so mutating it in place (`gun.TalentTree[id] = lvl`) marks
            // nothing as changed and SaveChanges() writes no UPDATE — activation was silently lost on relog, which
            // is why an already-activated node came back deactivated. Replacing the instance is what EF notices.
            Dictionary<ulong, uint> updatedTree = new(gun.TalentTree)
            {
                [pointId] = level,
            };

            gun.TalentTree = updatedTree;
            db.SaveChanges();

            // The node also claims its key: Fixed Key nodes put an id in the doll's private list, the Common /
            // Expansion Key nodes fill the public slots. Recorded only for nodes that are actually active.
            bool claimed = TalentKeyClaims.Apply(tableService, gun);

            if (claimed) db.SaveChanges();

            Log.Information("GunTalentLvUp: doll {Doll} node {Point} -> level {Level} ({Count} node(s) unlocked)",
                gun.GunId, pointId, level, gun.TalentTree.Count);

            connection.Send(new SC_GunTalentLvUp
            {
                TalentId = request.TalentId,
                GroupId = request.GroupId,
                // `level` (field 3) is deprecated and omitted.
                //
                // Field 5 (`FKOIBNPGCME`) is NOT the activation level and NOT the node id — it is the doll's whole
                // activation mask, the same value `Gun.DKKBDFJPOOA` (field 51) carries, and the client REPLACES its
                // tree state with it. Retail's only captured reply is `2a 01 01` = [1], which reads as "level 1"
                // but is really "the root and nothing else is active" — the person in that capture had activated
                // exactly one node, so the two readings were indistinguishable for twenty phases.
                //
                // Sending [1] (or the point id) therefore overwrote the client's mask with a single bit: every
                // other node went dark the instant anything was activated, while the server's own state stayed
                // correct. That collapse is what P250 chased; the point id produced the same thing with many bits
                // set, which is what paid out unrelated nodes' rewards (P228's "phantom rewards").
                FKOIBNPGCME = { DollTalentMask.Build(tableService, gun) },
            });

            // Retail follows the reply with the cost confirmation (steam7: 11202 + 11212); the client uses it to
            // update the displayed material counts and to repaint the node. See PushTalentCost.
            PushTalentCost(connection, node.Cost, items);

            if (claimed)
            {
                // A claim changed the doll record itself — f44/f47, plus the Common Key node when this activation
                // completed the spine. The node, the ring and the key belt all render from messages rather than from
                // the activation reply, so without these two pushes the key column only came right after a relog
                // (P366).
                PushRoster(connection);
                PushKeyList(connection);
            }
        }

        /// <summary>Highest expansion tier: tier 1 caps at level 20, tier 5 at 60.</summary>
        private const uint MaxGunClass = 5;
        /// <summary>Level cap for an expansion tier: 20, 30, 40, 50, 60.</summary>
        private static uint LevelCapForClass(uint gunClass) => 20 + ((Math.Clamp(gunClass, 1, MaxGunClass) - 1) * 10);

        public override void HandleGunRemouldingPlugins(CS_GunRemouldingPlugins request, Connection connection)
        {
                connection.Send(4,
                    new SC_GunRemouldingPlugins
                    {
                        RemouldingPlugins =
                        {
                            new GunRemouldingPlugin
                            {
                                Id = 1835910277177040896UL,
                                StcId = 983201,
                                ACEIFDEGLMH =
                                {
                                    1200201,
                                    2300501,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1846099719155113984UL,
                                StcId = 984102,
                                ACEIFDEGLMH =
                                {
                                    1100302,
                                    2100701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1843288636979699712UL,
                                StcId = 983301,
                                ACEIFDEGLMH =
                                {
                                    1300101,
                                    2100201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1839071274439041024UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100201,
                                    2100301,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1829565371798020096UL,
                                StcId = 984202,
                                ACEIFDEGLMH =
                                {
                                    1200402,
                                    2400701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1846544928750985216UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100401,
                                    2300501,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1845186142339620864UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300302,
                                    2200201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1830929806184701952UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100301,
                                    2400201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1832835441797128192UL,
                                StcId = 983301,
                                ACEIFDEGLMH =
                                {
                                    1300401,
                                    2100701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1845005422894800896UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300402,
                                    2300801,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1858088292359102464UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100301,
                                    2400101,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1836550333413744640UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400101,
                                    2300101,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1841010189906501632UL,
                                StcId = 984402,
                                ACEIFDEGLMH =
                                {
                                    1400202,
                                    2100201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1835280701670318080UL,
                                StcId = 984202,
                                ACEIFDEGLMH =
                                {
                                    1200302,
                                    2200701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1838893343599255552UL,
                                StcId = 984402,
                                ACEIFDEGLMH =
                                {
                                    1400102,
                                    2200301,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1842370612705648640UL,
                                StcId = 984402,
                                ACEIFDEGLMH =
                                {
                                    1400102,
                                    2100601,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1857996740069711872UL,
                                StcId = 983301,
                                ACEIFDEGLMH =
                                {
                                    1300401,
                                    2200801,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1843288855838482432UL,
                                StcId = 984402,
                                ACEIFDEGLMH =
                                {
                                    1400302,
                                    2200801,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1834636826666622976UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100101,
                                    2100801,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1845459095485702144UL,
                                StcId = 984202,
                                ACEIFDEGLMH =
                                {
                                    1200202,
                                    2400401,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1840808736761864192UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400201,
                                    2400201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1842370402064556032UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100101,
                                    2200601,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1830196550596321280UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400301,
                                    2400401,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1831464973352591360UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400401,
                                    2300401,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1842097119480012800UL,
                                StcId = 985102,
                                ACEIFDEGLMH =
                                {
                                    1100203,
                                    2400101,
                                    2101001,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1827044870051618816UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300302,
                                    2200101,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1834013572877803520UL,
                                StcId = 983101,
                                ACEIFDEGLMH =
                                {
                                    1100201,
                                    2200701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1856336655181438976UL,
                                StcId = 983201,
                                ACEIFDEGLMH =
                                {
                                    1200301,
                                    2100301,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1845640086511706112UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300302,
                                    2300501,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1828925846182715392UL,
                                StcId = 985102,
                                ACEIFDEGLMH =
                                {
                                    1100303,
                                    2400202,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = true,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1826204793002024960UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400301,
                                    2400201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1826383457987616768UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400101,
                                    2400201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1833379456729767936UL,
                                StcId = 983201,
                                ACEIFDEGLMH =
                                {
                                    1200301,
                                    2200401,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1844548013226221568UL,
                                StcId = 984102,
                                ACEIFDEGLMH =
                                {
                                    1100102,
                                    2300101,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1845818391211827200UL,
                                StcId = 984202,
                                ACEIFDEGLMH =
                                {
                                    1200302,
                                    2200101,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1839905421879435264UL,
                                StcId = 984402,
                                ACEIFDEGLMH =
                                {
                                    1400302,
                                    2100401,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1846545133357522944UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300302,
                                    2400201,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1832285033641041920UL,
                                StcId = 983201,
                                ACEIFDEGLMH =
                                {
                                    1200301,
                                    2300501,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1837905451422867456UL,
                                StcId = 984302,
                                ACEIFDEGLMH =
                                {
                                    1300202,
                                    2100301,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1827847029261361152UL,
                                StcId = 983401,
                                ACEIFDEGLMH =
                                {
                                    1400101,
                                    2300701,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                            new GunRemouldingPlugin
                            {
                                Id = 1828489963575992320UL,
                                StcId = 983301,
                                ACEIFDEGLMH =
                                {
                                    1300101,
                                    2200601,
                                },
                                GunId = 0,
                                MDFIDAFPBJN = false,
                            },
                        },
                    });
        }

        public override void HandleGunCostume(CS_GunCostume request, Connection connection)
        {
            // The costume message carries no parts: switching outfit leaves the accessory selection alone.
            SaveGunCostume(connection, request.GunId, request.CostumeId, null);

            connection.Send(new SC_GunCostume
            {
                GunId = request.GunId,
                CostumeId = request.CostumeId,
            });
        }

        public override void HandleGunCostumeParts(CS_GunCostumeParts request, Connection connection)
        {
            SaveGunCostume(connection, request.GunId, request.CostumeId, request.CostumeParts);

            connection.Send(new SC_GunCostumeParts
            {
                CostumeId = request.CostumeId,
                CostumeParts = request.CostumeParts,
                LLLFHFLGNCH = request.LLLFHFLGNCH,
            });
        }

        /// <summary>
        /// Persists the outfit a doll is wearing. The client only *sends* the choice; the gun list it gets at
        /// login reads <c>Gun.Costume</c> / <c>Gun.CostumeParts</c> straight off these two columns, so
        /// echoing the request back without saving leaves every doll in its default outfit on the next launch
        /// (P156).
        /// </summary>
        private void SaveGunCostume(Connection connection, uint gunId, uint costumeId, uint? costumeParts)
        {
            if (connection.Account is null) return;
            uint uid = connection.Account.Uid;

            GunEntity? gun = inventoryService.GetPlayerInventory<GunEntity>(uid)
                .FirstOrDefault(g => g.GunId == gunId);

            if (gun is null)
            {
                Log.Warning("GunCostume: uid {Uid} has no doll {Doll}", uid, gunId);
                return;
            }

            // 0 is "no outfit override" and is always allowed; anything else has to be owned, otherwise a
            // client could point a doll at a costume the account never received.
            if (costumeId != 0 &&
                !inventoryService.GetPlayerInventory<CostumeEntity>(uid).Any(c => c.CostumeId == costumeId))
            {
                Log.Warning("GunCostume: uid {Uid} does not own costume {Costume} (doll {Doll})",
                    uid, costumeId, gunId);
                return;
            }

            if (gun.CostumeId == costumeId && (costumeParts is null || gun.CostumeParts == costumeParts))
                return;

            gun.CostumeId = costumeId;

            if (costumeParts is uint parts)
                gun.CostumeParts = parts;

            db.SaveChanges();

            Log.Information("GunCostume: doll {Doll} wearing {Costume}, parts {Parts}",
                gunId, costumeId, costumeParts is uint p ? p : gun.CostumeParts);
        }

        public override void HandleGetGunRemouldingPluginLockPlan(CS_GetGunRemouldingPluginLockPlan request, Connection connection)
        {
                connection.Send(new SC_GetGunRemouldingPluginLockPlan
                {
                    DJNPEOFHKHD = new AOEAJGGGBBM
                    {
                        COFDFFJMNMA = false,
                    },
                });
        }

        public override void HandleGunSelected(CS_GunSelected request, Connection connection)
        {
            connection.Send(new SC_GunSelected
            {
                GunId = request.GunId,
                KOPLHBNFPIN = request.KOPLHBNFPIN,
            });
        }

        /// <summary>
        /// Re-sends the full doll roster so screens that render from the doll record — the Key Regulation ring in
        /// particular — repaint after a server-side change.
        /// </summary>
        /// <remarks>
        /// `SC_NewGun` is ignored by the ring screen (verified: the client answered with nothing and did not
        /// change), while `SC_Guns` is the message it rebuilds from. Safe to push mid-session since P253: the P250
        /// corruption came from field 5 carrying `[1]` instead of the activation mask.
        /// </remarks>
        /// <summary>
        /// Re-sends the account key inventory so the store room and the key picker stop showing a key as bound to a
        /// doll the moment it leaves its ring (or start showing it when it enters).
        /// </summary>
        private void PushKeyList(Connection connection)
        {
            if (connection.Account is null) return;

            connection.Send(PublicTalentHandler.Build(inventoryService, tableService, connection.Account.Uid));
        }

        private void PushRoster(Connection connection)
        {
            if (connection.Account is null) return;

            SC_Guns roster = new();

            foreach (GunEntity entity in db.Guns.Where(candidate => candidate.Account.Uid == connection.Account.Uid).ToList())
            {
                roster.Guns.Add(entity.ToProtoGunCharacter(tableService));
            }

            connection.Send(roster);
        }

        /// <summary>
        /// Installs a Fixed Key into one of the doll's three Exclusive Key slots.
        /// </summary>
        /// <remarks>
        /// This is the Key Regulation ring's install action for the left-hand ring. The base class threw
        /// <c>NotImplementedException</c> and sent nothing, which is exactly the "loading symbol, then nothing"
        /// the player saw: the client waits for <c>SC_GunPrivateTalentSkillItemBelong2</c> before it stops spinning.
        /// The server records the choice (field 42 is the equip list) and echoes the doll's resulting slots.
        /// </remarks>
        public override void HandleGunPrivateTalentSkillItemBelong2(CS_GunPrivateTalentSkillItemBelong2 request, Connection connection)
        {
            uint keyId = request.PrivateTalentSkillItemId;
            uint? keyType = TalentKeyClaims.KeyType(tableService, keyId);

            Log.Information("GunPrivateTalentSkillItemBelong2: gun {Gun} slot {Slot} key {Key} (type {Type})",
                request.GunId, request.Slot, keyId, keyType?.ToString() ?? "?");

            if (connection.Account is null) return;

            if (keyId == 0)
            {
                // Nothing to change, but the client must still be answered or it spins.
                SC_GunPrivateTalentSkillItemBelong2 emptyReply = new() { GunId = request.GunId };

                GunEntity? owner = db.Guns.FirstOrDefault(entity =>
                    entity.GunId == request.GunId && entity.Account.Uid == connection.Account.Uid);

                if (owner is not null) emptyReply.GunPrivateTalents.AddRange(owner.PrivateTalentSkillItems);

                connection.Send(emptyReply);
                return;
            }

            // Loaded through THIS handler's context so the change is tracked and actually saved. The inventory
            // service returns instances this context does not track, so every install was echoed correctly and then
            // silently discarded — each new key wiped the previous one from the ring and nothing survived a relog.
            GunEntity? gun = db.Guns.FirstOrDefault(entity =>
                entity.GunId == request.GunId && entity.Account.Uid == connection.Account.Uid);

            if (gun is null)
            {
                Log.Warning("GunPrivateTalentSkillItemBelong2: uid {Uid} has no doll {Gun}",
                    connection.Account.Uid, request.GunId);
                return;
            }

            bool belongs = keyType switch
            {
                // Fixed keys and the Peak key both arrive on this private message; Common keys may too.
                1 or 3 => TalentKeyClaims.IsFixedKeyOf(tableService, gun.GunId, keyId),
                2 => TalentKeyClaims.IsPublicKeyOf(tableService, gun.GunId, keyId),
                _ => false,
            };

            if (!belongs)
            {
                Log.Warning("GunPrivateTalentSkillItemBelong2 refused: key {Key} does not belong to doll {Gun}",
                    keyId, gun.GunId);
            }
            else if (keyType == 3)
            {
                // The client sends this same message to install AND to uninstall a Peak key — there is no other
                // signal — so the flag toggles. The key rides on field 52 only while the flag is set.
                // TOGGLE, and the message carries no intent: install and uninstall are the same request
                // (`{ gunId, privateTalentSkillItemId 921017 }` either way, verified in the log), so the only
                // signal is the state itself. Toggling is correct BECAUSE the roster push below makes the client
                // show the new state — before that fix the client never learned it was installed and every click
                // meant "install", which made the toggle flip on each click.
                gun.IsPeakTalentKeyInstalled = !gun.IsPeakTalentKeyInstalled;
                db.SaveChanges();

                // Repaint the ring, which renders the Peak slot from field 52 in the doll record.
                PushRoster(connection);
                PushKeyList(connection);

                Log.Information("Peak key {Key} on doll {Gun} -> installed {Installed}",
                    keyId, gun.GunId, gun.IsPeakTalentKeyInstalled);
            }
            else
            {
                uint[] items = (uint[])gun.PrivateTalentSkillItems.Clone();

                int existing = Array.IndexOf(items, keyId);

                if (existing >= 0)
                {
                    // Already in the ring: the same request means "take it out".
                    items[existing] = 0;
                }
                else
                {
                    int slot = Math.Clamp((int)request.Slot, 0, items.Length - 1);
                    items[slot] = keyId;
                }

                gun.PrivateTalentSkillItems = items;
                db.SaveChanges();

                PushKeyList(connection);
            }

            SC_GunPrivateTalentSkillItemBelong2 reply = new() { GunId = request.GunId };
            reply.GunPrivateTalents.AddRange(gun.PrivateTalentSkillItems);

            connection.Send(reply);
        }

        public override void HandleGunPublicTalentSkillItemBelong2(CS_GunPublicTalentSkillItemBelong2 request, Connection connection)
        {
            uint keyId = (uint)(request.PublicTalentSkillItemUid & 0xFFFFF);

            Log.Information("GunPublicTalentSkillItemBelong2: gun {Gun} slot {Slot} uid {Uid} -> key {Key}",
                request.GunId, request.Slot, request.PublicTalentSkillItemUid, keyId);

            if (connection.Account is null) return;

            GunEntity? gun = db.Guns.FirstOrDefault(entity =>
                entity.GunId == request.GunId && entity.Account.Uid == connection.Account.Uid);

            if (gun is null)
            {
                Log.Warning("GunPublicTalentSkillItemBelong2: uid {Uid} has no doll {Gun}",
                    connection.Account.Uid, request.GunId);
                return;
            }

            if (request.PublicTalentSkillItemUid == 0)
            {
                // UNINSTALL: the client sends the SLOT and no uid — `{ gunId 1017, slot 1 }` (verified in the log).
                // Clearing the first occupied slot instead removed the wrong key: emptying slot 2 took the key out
                // of slot 1. The slot is honoured verbatim; only a request with no slot at all falls back to 0.
                uint[] current = (uint[])gun.PublicTalentSkillItems.Clone();
                ulong[] currentUids = (ulong[])gun.PublicTalentSkillItemsUid.Clone();

                int target = Math.Clamp((int)request.Slot, 0, current.Length - 1);

                if (current[target] != 0)
                {
                    Log.Information("GunPublicTalentSkillItemBelong2: uninstalled key {Key} from doll {Gun} slot {Slot}",
                        current[target], gun.GunId, target);

                    current[target] = 0;
                    currentUids[target] = 0;

                    gun.PublicTalentSkillItems = current;
                    gun.PublicTalentSkillItemsUid = currentUids;
                    db.SaveChanges();
                }

                SC_GunPublicTalentSkillItemBelong2 clearReply = new()
                {
                    Gun1 = new GunAndSkills { GunId = request.GunId },
                };

                clearReply.Gun1.PublicSkillItem.AddRange(gun.PublicTalentSkillItems);
                clearReply.Gun1.PublicSkillItemUid.AddRange(gun.PublicTalentSkillItemsUid);

                connection.Send(clearReply);

                // The ring renders public slots from the doll record, which this reply does not carry; and the key
                // list must be re-sent or the store room keeps calling the key "equipped on Groza".
                PushRoster(connection);
                PushKeyList(connection);

                return;
            }

            if (!TalentKeyClaims.IsPublicKeyOf(tableService, gun.GunId, keyId))
            {
                Log.Warning(
                    "GunPublicTalentSkillItemBelong2 refused: key {Key} (uid {Uid}) does not belong to doll {Gun}",
                    keyId, request.PublicTalentSkillItemUid, gun.GunId);
            }
            else
            {
                uint[] items = (uint[])gun.PublicTalentSkillItems.Clone();
                ulong[] uids = (ulong[])gun.PublicTalentSkillItemsUid.Clone();

                int existing = Array.IndexOf(items, keyId);

                if (existing >= 0)
                {
                    // Same request again = uninstall.
                    items[existing] = 0;
                    uids[existing] = 0;
                }
                else
                {
                    // A key instance sits in ONE ring at a time. Installing a Common (universal) key that another doll
                    // is already using MOVES it — the client tracks the key by a single instance id, so leaving the old
                    // copy in place made both dolls render it as equipped ("Groza and Vector are using the keys at the
                    // same time"). Fixed and Peak keys are doll-bound and never reach this path.
                    if (TalentKeyClaims.IsPublicKeyOf(tableService, gun.GunId, keyId))
                    {
                        foreach (GunEntity other in db.Guns
                                     .Where(candidate => candidate.Account.Uid == connection.Account.Uid
                                                         && candidate.GunId != gun.GunId)
                                     .ToList())
                        {
                            int held = Array.IndexOf(other.PublicTalentSkillItems, keyId);

                            if (held < 0) continue;

                            uint[] otherItems = (uint[])other.PublicTalentSkillItems.Clone();
                            ulong[] otherUids = (ulong[])other.PublicTalentSkillItemsUid.Clone();

                            otherItems[held] = 0;
                            otherUids[held] = 0;

                            other.PublicTalentSkillItems = otherItems;
                            other.PublicTalentSkillItemsUid = otherUids;

                            Log.Information(
                                "GunPublicTalentSkillItemBelong2: key {Key} moved from doll {From} slot {Slot} to doll {To}",
                                keyId, other.GunId, held, gun.GunId);
                        }
                    }

                    int slot = Math.Clamp((int)request.Slot, 0, items.Length - 1);
                    items[slot] = keyId;
                    uids[slot] = request.PublicTalentSkillItemUid;
                }

                gun.PublicTalentSkillItems = items;
                gun.PublicTalentSkillItemsUid = uids;
                db.SaveChanges();

                // Read back what the database actually holds before replying. The first reply for a slot-1 install
                // came out as `[0,0,0]` even though the request was accepted, which made the ring and the reply
                // disagree; the reply must describe persisted state, never an in-memory guess.
                db.Entry(gun).Reload();

                Log.Information("GunPublicTalentSkillItemBelong2: doll {Gun} public slots now [{Slots}]",
                    gun.GunId, string.Join(",", gun.PublicTalentSkillItems));

                // The ring renders from the DOLL RECORD, so the doll that lost the key needs a roster push too —
                // without it the old copy stayed on screen and the same key looked equipped on two dolls at once
                // while the database held only one (verified: the move logged correctly, the client did not change).
                PushRoster(connection);
                PushKeyList(connection);
            }

            SC_GunPublicTalentSkillItemBelong2 reply = new()
            {
                Gun1 = new GunAndSkills { GunId = request.GunId },
                Public1 = new PublicSkillItem
                {
                    Id = request.PublicTalentSkillItemUid,
                    StcId = keyId,
                    GunId = request.GunId,
                    Locked = 0,
                },
            };

            reply.Gun1.PublicSkillItem.AddRange(gun.PublicTalentSkillItems);
            reply.Gun1.PublicSkillItemUid.AddRange(gun.PublicTalentSkillItemsUid);

            connection.Send(reply);
        }

        /// <summary>
        /// Installs or removes the doll's Affinity Key (`TalentKeyData` type 4) in her affinity ring.
        /// </summary>
        /// <remarks>
        /// `CS_GunLoveTalentSkillItemBelong` (**11193**) is its own message — not the Common ring's 11141 and not the
        /// Fixed ring's 11139 — so the generated base threw `NotImplementedException` and the client spun. Live
        /// evidence, first install attempt on Groza: `{ gunId 1017, publicTalentSkillItemUid 13835058056349476521 }`,
        /// i.e. key `911017`, with no slot field (the affinity ring is a single slot).
        /// <para>
        /// The reply mirrors the Common ring's shape (`GunAndSkills` + `PublicSkillItem`) because the client repaints
        /// the ring from the doll record and the belt from the key list — both are pushed, or the install looks
        /// accepted while the screen and the store room keep saying "not equipped".
        /// </para>
        /// </remarks>
        public override void HandleGunLoveTalentSkillItemBelong(CS_GunLoveTalentSkillItemBelong request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;
            uint keyId = (uint)(request.PublicTalentSkillItemUid & 0xFFFFF);

            GunEntity? gun = db.Guns.FirstOrDefault(entity =>
                entity.GunId == request.GunId && entity.Account.Uid == uid);

            if (gun is null)
            {
                Log.Warning("GunLoveTalentSkillItemBelong: uid {Uid} has no doll {Gun}", uid, request.GunId);
                connection.Send(new SC_GunLoveTalentSkillItemBelong { Gun1 = new GunAndSkills { GunId = request.GunId } });
                return;
            }

            if (request.PublicTalentSkillItemUid == 0)
            {
                Log.Information("GunLoveTalentSkillItemBelong: doll {Gun} affinity ring cleared (was key {Key})",
                    gun.GunId, gun.LoveTalentSkillItem);

                gun.LoveTalentSkillItem = 0;
                gun.LoveTalentSkillItemUid = 0;
                db.SaveChanges();

                ReplyLoveKey(connection, gun, 0, 0);
                return;
            }

            uint expected = AffinityDefaults.KeyId(tableService, gun.GunId, gun.LoveLevel);
            bool isAffinityKey = tableService.GetTable<TalentKeyData>()
                .Any(row => row.TalentKeyId == keyId && row.TalentKeyType == 4);

            if (!isAffinityKey)
            {
                Log.Warning(
                    "GunLoveTalentSkillItemBelong refused: key {Key} (uid {Uid}) is not an affinity key (doll {Gun} owns {Expected})",
                    keyId, request.PublicTalentSkillItemUid, gun.GunId, expected);

                ReplyLoveKey(connection, gun, 0, 0);
                return;
            }

            // ANY affinity key fits ANY doll's ring — the client offers every one of them, and the doll's own key only
            // carries extra bonuses on her ("provides additional bonuses when equipped by Phaetusa"). Refusing a
            // foreign key is what made "Replacement successful" leave the old key in place: the client sent
            // `{ gunId 1017, uid … }` for key 911078 (Faelynn's) and got an empty reply back.
            //
            // One instance sits in one ring: installing a key another doll holds MOVES it, exactly like the Common
            // ring (P263), so the previous holder is cleared and reported in `Gun2`.
            GunEntity? previous = db.Guns.FirstOrDefault(entity =>
                entity.Account.Uid == uid && entity.GunId != gun.GunId && entity.LoveTalentSkillItem == keyId);

            if (previous is not null)
            {
                Log.Information("GunLoveTalentSkillItemBelong: key {Key} moved from doll {From} to doll {To}",
                    keyId, previous.GunId, gun.GunId);

                previous.LoveTalentSkillItem = 0;
                previous.LoveTalentSkillItemUid = 0;
            }

            gun.LoveTalentSkillItem = keyId;
            gun.LoveTalentSkillItemUid = request.PublicTalentSkillItemUid;
            db.SaveChanges();

            Log.Information("GunLoveTalentSkillItemBelong: doll {Gun} affinity ring -> key {Key} (uid {Uid})",
                gun.GunId, keyId, request.PublicTalentSkillItemUid);

            ReplyLoveKey(connection, gun, keyId, request.PublicTalentSkillItemUid, previous);
        }

        /// <summary>Pushes the repaint the affinity ring needs, then answers 11193.</summary>
        /// <param name="previous">The doll that held the key until this request; reported in `Gun2` so her ring repaints too.</param>
        private void ReplyLoveKey(Connection connection, GunEntity gun, uint keyId, ulong keyUid, GunEntity? previous = null)
        {
            PushRoster(connection);
            PushKeyList(connection);

            SC_GunLoveTalentSkillItemBelong reply = new()
            {
                Gun1 = new GunAndSkills { GunId = gun.GunId },
            };

            if (previous is not null)
            {
                reply.Gun2 = new GunAndSkills { GunId = previous.GunId };
            }

            if (keyId != 0)
            {
                reply.Public1 = new PublicSkillItem
                {
                    Id = keyUid,
                    StcId = keyId,
                    GunId = gun.GunId,
                    Locked = 0,
                };
            }

            connection.Send(reply);
        }

        /// <summary>
        /// Installs or removes a public talent skill item (Common / Expansion Key) in the doll's Key Regulation ring.
        /// </summary>
        /// <remarks>
        /// The ids are the instance ids the server issued in field 45: `0xB0…` for a Common Key, `0xB1…` for an
        /// Expansion Key, with the doll id in bits 20-51 and the key id in the low 20 bits (see
        /// <see cref="TalentKeyClaims.InstanceId"/>). Installing is the PLAYER's action, so it is the only place that
        /// writes the equip list (field 43); the server never equips on its own. EF tracks the property, not the
        /// array contents, so the arrays are replaced rather than mutated.
        /// </remarks>
        public override void HandleLockGunPublicTalentItem(CS_LockGunPublicTalentItem request, Connection connection)
        {
            Log.Information(
                "LockGunPublicTalentItem: uid {Uid} {Count} key(s) [{Ids}] locked {Locked}",
                connection.Account?.Uid, request.Ids.Count, string.Join(",", request.Ids), request.Locked);

            if (connection.Account is not null)
            {
                List<GunEntity> guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid).ToList();

                foreach (ulong instanceId in request.Ids)
                {
                    uint gunId = (uint)((instanceId >> 20) & 0xFFFFFFFF);
                    uint keyId = (uint)(instanceId & 0xFFFFF);

                    GunEntity? gun = guns.FirstOrDefault(entity => entity.GunId == gunId);

                    if (gun is null || keyId == 0) continue;

                    int slot = Array.IndexOf(gun.PublicTalentSkillItems, request.Locked ? 0u : keyId);

                    if (request.Locked && slot < 0)
                    {
                        // No free slot; replace the last one rather than growing the record beyond the protocol's
                        // three-slot shape.
                        slot = gun.PublicTalentSkillItems.Length - 1;
                    }

                    if (slot < 0) continue;

                    uint[] items = (uint[])gun.PublicTalentSkillItems.Clone();
                    ulong[] uids = (ulong[])gun.PublicTalentSkillItemsUid.Clone();

                    items[slot] = request.Locked ? keyId : 0;
                    uids[slot] = request.Locked ? instanceId : 0;

                    gun.PublicTalentSkillItems = items;
                    gun.PublicTalentSkillItemsUid = uids;
                    db.SaveChanges();
                }
            }

            SC_LockGunPublicTalentItem reply = new() { Locked = request.Locked };
            reply.Ids.AddRange(request.Ids);

            connection.Send(reply);
        }
    }
}
