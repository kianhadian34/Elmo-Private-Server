using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Extensions;
using NTRSimulator.GameServer.Services;
using Serilog;

namespace NTRSimulator.GameServer.Handlers
{
    public sealed class SimCombatHandler(
        IWeaponModService weaponModService,
        IInventoryService inventoryService,
        IItemService itemService) : SimCombatHandlerBase
    {
        public override void HandleSimCombatInfo(CS_SimCombatInfo request, Connection connection)
        {
            connection.Send(new SC_SimCombatInfo
            {
                Info = new SimCombatInfo { AdvancedMaxLevel = 0 },
            });
        }

        public override void HandleSimCombatMythicInfo(CS_SimCombatMythicInfo request, Connection connection)
        {
            connection.Send(
            new SC_SimCombatMythicInfo
            {
                StageInfo = { },
                GroupIds =
                { },
                NextTime = 0,
                CanRecive = false,
                Info = new EKOHFHNPMFN
                {
                    JMMDJGMFEIG = 0,
                    StageInfo = { },
                    ELECCHPPDOD = { },
                },
            }
            );
        }

        public override void HandleSimCombatMythicHardInfo(CS_SimCombatMythicHardInfo request, Connection connection)
        {
            connection.Send(
            new SC_SimCombatMythicHardInfo
            {
                Current =
                {
                    new CBMLKOLAIJA.Types.HDBBHGABLCP
                    {
                        EPCCANNLACO = 26,
                        JOCEPCJGCDA = { },
                        PlanId = 180026,
                    },
                },
            }
            );
        }

        public override void HandleSimCombatResourceInfo(CS_SimCombatResourceInfo request, Connection connection)
        {
            connection.Send(
            new SC_SimCombatResourceInfo
            {
                SimCombatResource = { },
            }
            );
        }

        /// <summary>
        /// `CS_SimCombatWeaponModAssignedDrop` (20066) — a Target Study mission finished and the client asks for its
        /// attachments (P320).
        /// </summary>
        /// <remarks>
        /// Decoded from `tools/captures/steam3.0-target-study.pcap`: the client names the mission
        /// (`stage_id 27108`), the server is expected to answer with one `SC_NewGunWeaponMod` per attachment, then
        /// re-send the item list. Two attachments were granted in that session, so <see cref="DropsPerClear"/> is 2 —
        /// an observation, not a rule; the request's other two fields (`OMCNCBCGMEB`, `HDABMJHKFIE`) are still
        /// unidentified and are therefore ignored rather than guessed at.
        /// <para>
        /// `suit_power_id` and `exp` are left 0: retail's captured mod carried 9 and 2, but which of the two unknown
        /// request fields feeds them is exactly what is not known yet. A zero simply omits the field, which is what
        /// our builder already handles correctly (P315).
        /// </para>
        /// </remarks>
        public override void HandleSimCombatWeaponModAssignedDrop(
            CS_SimCombatWeaponModAssignedDrop request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;
            uint stageId = request.StageId;

            List<GunWeaponMod> granted = [];
            HashSet<uint> owned = [.. weaponModService.GetPlayerWeaponMods(uid).Select(m => m.WeaponModId)];
            List<(uint Id, int Count)> drops = [.. TargetStudyPools.RollItems(stageId)];
            int crystals = 0;

            for (int i = 0; i < DropsPerClear; i++)
            {
                uint stc = TargetStudyPools.Roll(stageId);
                if (stc == 0) break;

                if (!owned.Add(stc))
                {
                    // A duplicate is auto-dismantled rather than stacked: the capture shows SC_DropCollect paying
                    // item 200 (Focusing Crystal Cluster) x30 for exactly this case.
                    crystals += CrystalsPerDuplicate;
                    continue;
                }

                WeaponModEntity entity = new()
                {
                    WeaponModId = stc,
                    // Retail's own `locked` values are ~1.2e12 and appear in no table, so they are generated per
                    // grant. Milliseconds since the epoch lands in the same magnitude and is monotonic per drop.
                    Uid = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (ulong)i,
                    Level = 0,
                    Field5 = 0,
                    Field6 = 0,
                    Field7 = 0,
                };

                weaponModService.AddWeaponMod(uid, entity);
                granted.Add(entity.ToProtoWeaponMod());
            }

            // Retail answers the request itself with an EMPTY 20067 (0 B in the capture) and then pushes the
            // attachments as separate 11062s. Omitting the empty reply leaves the client's request unpaired.
            connection.Send(new SC_SimCombatWeaponModAssignedDrop());

            if (granted.Count == 0)
            {
                Log.Warning("SimCombatWeaponModAssignedDrop: stage {Stage} has no pool; nothing granted", stageId);
                return;
            }

            foreach (GunWeaponMod mod in granted)
                connection.Send(new SC_NewGunWeaponMod { Mod = mod });

            if (crystals > 0) drops.Add((FocusingCrystalItemId, crystals));

            if (drops.Count > 0)
            {
                SC_DropCollect collect = new();
                foreach ((uint id, int count) in drops)
                {
                    GrantItem(uid, id, count);
                    collect.Drops.Add(new UserDropCache { ItemId = id, ItemNum = (uint)count });
                    Log.Information("SimCombatWeaponModAssignedDrop: +{Count} of item {Item}", count, id);
                }

                connection.SendAutoEncrypted(collect);
            }

            // The capture shows a full item list after the grant rather than a delta, so mirror that.
            ItemEntity[] items = inventoryService.GetPlayerInventory<ItemEntity>(uid);
            if (items.Length > 0)
            {
                SC_Items refresh = new();
                foreach (ItemEntity item in items) refresh.Items[item.ItemId] = item.Count;
                connection.SendAutoEncrypted(refresh);
            }

            Log.Information("SimCombatWeaponModAssignedDrop: uid {Uid} stage {Stage} granted {Count} attachment(s): {Ids}",
                uid, stageId, granted.Count, string.Join(",", granted.Select(m => m.StcId)));
        }

        /// <summary>
        /// Adds to an item stack. `IItemService.AddItem` only inserts, so an existing stack is removed and re-added
        /// with the combined count — otherwise a second clear would create a duplicate row the client cannot show.
        /// </summary>
        private void GrantItem(uint uid, uint itemId, int count)
        {
            ItemEntity? existing = inventoryService.GetPlayerInventory<ItemEntity>(uid)
                .FirstOrDefault(item => item.ItemId == itemId);

            int total = count;
            if (existing is not null)
            {
                total += existing.Count;
                itemService.RemoveItem(uid, existing);
            }

            itemService.AddItem(uid, new ItemEntity { ItemId = itemId, Count = total, Type = existing?.Type ?? 0 });
        }

        /// <summary>Attachments granted per cleared Target Study mission — from the captured session (P318/P320).</summary>
        private const int DropsPerClear = 2;

        /// <summary>Focusing Crystal Cluster, paid out per auto-dismantled duplicate (capture: 200 x30).</summary>
        private const uint FocusingCrystalItemId = 200;

        private const int CrystalsPerDuplicate = 30;
    }
}
