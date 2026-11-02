using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Protocol;
using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Services;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// Serves the account-level key inventory — the list the Key Regulation picker and the store room read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `GunId` on an entry means "bound to this doll", which the client renders as <b>already equipped</b>. Retail
    /// therefore leaves it unset on keys that are merely owned (its captured list contains bare
    /// `{uid, stcId}` entries) and only sets it for keys actually installed in a doll's ring. Putting the doll id on
    /// every entry made the store room claim "Groza — Already Equipped" while the ring was empty.
    /// </para>
    /// <para>
    /// The Expansion (Peak) Key is deliberately absent: retail's list holds 119 distinct ids across two captures and
    /// not one is in the 920xxx Peak range — that key lives only in the doll record (field 52).
    /// </para>
    /// </remarks>
    public sealed class PublicTalentHandler(
        IInventoryService inventoryService,
        ITableService tableService) : PublicTalentHandlerBase
    {
        public override void HandlePublicTalentSkillItems(CS_PublicTalentSkillItems request, Connection connection)
        {
            if (connection.Account is null) return;

            SC_PublicTalentSkillItems reply = Build(inventoryService, tableService, connection.Account.Uid);

            Serilog.Log.Information(
                "PublicTalentSkillItems: uid {Uid} -> {Count} item(s) across {Dolls} doll(s)",
                connection.Account.Uid, reply.PublicSkillItems.Count,
                reply.PublicSkillItems.Select(item => item.GunId).Distinct().Count());

            connection.Send(reply);

            // Activation is NOT replayed here (P240/P253): field 5 of `SC_GunTalentLvUp` is the doll's activation
            // mask, and replaying it once per node overwrote the client's state with `1`, collapsing the tree.
        }

        /// <summary>
        /// Builds the account key list. Also sent directly after an install or uninstall so the picker and the store
        /// room stop showing a key as bound to a doll the moment it leaves the ring.
        /// </summary>
        public static SC_PublicTalentSkillItems Build(IInventoryService inventoryService, ITableService tableService, uint accountUid)
        {
            SC_PublicTalentSkillItems reply = new();

            // Account-wide: one entry per key id, and an INSTALLED entry always wins over the "merely owned" copy of
            // the same key. Common keys are universal, so the same id can be owned by one doll and installed on
            // another — without this the list carried duplicates and the client could not tell which was bound.
            HashSet<uint> emitted = [];

            void Add(uint stcId, ulong id, uint boundTo)
            {
                if (stcId == 0 || !emitted.Add(stcId)) return;

                reply.PublicSkillItems.Add(new PublicSkillItem
                {
                    Id = id,
                    StcId = stcId,
                    GunId = boundTo,
                    Locked = 0,
                    MDFIDAFPBJN = false,
                });
            }

            List<GunEntity> dolls = inventoryService.GetPlayerInventory<GunEntity>(accountUid).ToList();

            // Pass 1: installed keys (bound to their doll).
            foreach (GunEntity gun in dolls)
            {

                // 1. Keys installed in the doll's ring — bound, so the client shows them as equipped.
                for (int slot = 0; slot < gun.PublicTalentSkillItems.Length; slot++)
                {
                    uint installed = gun.PublicTalentSkillItems[slot];

                    if (installed == 0) continue;

                    ulong id = slot < gun.PublicTalentSkillItemsUid.Length ? gun.PublicTalentSkillItemsUid[slot] : 0;
                    Add(installed, id, gun.GunId);
                }

            }

            // Pass 2: owned but not installed — unbound, so the player can put them into any doll's ring.
            //
            // Ownership is the doll's own claim flag (field 44), which `TalentKeyClaims` now derives from the Common Key
            // node being active. A doll whose Helix has not reached that node owns no key, so nothing is listed for
            // her: the previous unconditional listing is what put every doll's key in the belt at login (P255/P366).
            foreach (GunEntity gun in dolls)
            {
                if (!gun.IsGetPublicTalentSkillItem) continue;

                if (TalentKeyClaims.CommonKey(tableService, gun.GunId) is uint commonKey)
                {
                    Add(commonKey, TalentKeyClaims.InstanceId(gun.GunId, commonKey, 0xB000000000000000UL), 0);
                }
            }

            // Pass 3: the doll-bound Affinity Key (`TalentKeyData` type 4, id = 910000 + dollId).
            //
            // It is a UNIVERSAL key the player owns account-wide and equips on the doll whose affinity earned it —
            // the affinity panel already prints it as "Claimed" at level 5, so the belt has to list it as owned and
            // unbound (GunId 0) or the claim points at nothing. Installing it stays the player's action, like every
            // other key. See `AffinityDefaults`, which also caps every doll at level 9 (NTR override).
            // 3a. INSTALLED affinity keys first. The ring accepts any affinity key on any doll, so an installed key can
            // belong to a different doll than the one wearing it; the bound entry must win over the owned one, and
            // `Add` keeps the first entry per stcId.
            foreach (GunEntity gun in dolls)
            {
                if (gun.LoveTalentSkillItem == 0) continue;

                Add(gun.LoveTalentSkillItem, gun.LoveTalentSkillItemUid, gun.GunId);
            }

            // 3b. Owned but not installed — unbound, so the player can put it into any doll's affinity ring.
            foreach (GunEntity gun in dolls)
            {
                uint ownedKey = AffinityDefaults.KeyId(tableService, gun.GunId, gun.LoveLevel);
                if (ownedKey == 0) continue;

                Add(ownedKey, TalentKeyClaims.InstanceId(gun.GunId, ownedKey, 0xC000000000000000UL), 0);
            }

            return reply;
        }
    }
}
