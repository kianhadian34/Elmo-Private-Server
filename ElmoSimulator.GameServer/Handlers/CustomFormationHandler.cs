using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;
using Serilog;
using System.Linq;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The account's saved battle formation. The client asks for it at login and uses it to build the player's
    /// team, so replying with an empty <c>PBEBLABCGEP</c> gave every battle an empty team: the arena loaded, the
    /// enemies acted, and no doll ever appeared (P162).
    /// </summary>
    /// <remarks>
    /// Each <c>BattleAiGun</c> is a doll *with its loadout* — weapon, weapon mods and talents — which is what
    /// the battle spawns. Values come straight off <see cref="GunEntity"/> so the formation matches the roster.
    /// The client's deployment limit is five slots, so at most five dolls are offered.
    /// </remarks>
    public sealed class CustomFormationHandler(IInventoryService inventoryService) : CustomFormationHandlerBase
    {
        private const int MaxFormationSlots = 5;

        public override void HandleGetCustomFormation(CS_GetCustomFormation request, Connection connection)
        {
            if (connection.Account is null) return;

            GunEntity[] guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid);

            // DCKBFGJJMFG is the group's id. Sending 0 makes the client treat the group as the null
            // formation and it goes on to send an empty formation in CS_StageInto (P165).
            CLHJOEOIFHP group = new() { Name = "Default", DCKBFGJJMFG = 1 };

            foreach (GunEntity gun in guns.Take(MaxFormationSlots))
            {
                BattleAiGun entry = new()
                {
                    GunId = gun.GunId,
                    WeaponId = gun.WeaponId,
                };

                entry.PrivateTalentSkillItems.AddRange(gun.PrivateTalentSkillItems);
                entry.PublicTalentSkillItemsUid.AddRange(gun.PublicTalentSkillItemsUid);

                group.Guns.Add(entry);
            }

            Log.Information("CustomFormation: uid {Uid} -> {Count} dolls [{Guns}]",
                connection.Account.Uid, group.Guns.Count,
                string.Join(",", group.Guns.Select(g => g.GunId)));

            connection.Send(new SC_GetCustomFormation
            {
                OGNHICHKFAD = new PBEBLABCGEP { KMPIHKFBAEP = { group } },
            });
        }
    }
}
