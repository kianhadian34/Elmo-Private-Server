using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The account's saved battle formation. The client asks for it at login and uses it to build the player's
    /// team, so replying with an empty <c>PBEBLABCGEP</c> gave every battle an empty team: the arena loaded, the
    /// enemies acted, and no doll ever appeared (P162).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each <c>BattleAiGun</c> is a doll *with its loadout* — weapon, weapon mods and talents — which is what
    /// the battle spawns. Values come straight off <see cref="GunEntity"/> so the formation matches the roster.
    /// </para>
    /// <para>
    /// **P541: the group is served with no guns.** The formation is what pre-placed a squad on the deployment screen,
    /// so it is now empty and the player picks whom to deploy; <c>CS_StageInto</c> carries the team they commit and the
    /// camps are built from that request, not from here. The group keeps a real id and name — the P165 note below still
    /// applies — and an empty `Guns` list is the "no saved team" state the client already handles.
    /// </para>
    /// </remarks>
    public sealed class CustomFormationHandler(IInventoryService inventoryService) : CustomFormationHandlerBase
    {
        public override void HandleGetCustomFormation(CS_GetCustomFormation request, Connection connection)
        {
            if (connection.Account is null) return;

            GunEntity[] guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid);

            // DCKBFGJJMFG is the group's id. Sending 0 makes the client treat the group as the null
            // formation and it goes on to send an empty formation in CS_StageInto (P165).
            CLHJOEOIFHP group = new() { Name = "Default", DCKBFGJJMFG = 1 };

            Log.Information("CustomFormation: uid {Uid} -> 0 dolls (P541: empty on purpose, {Count} in the roster)",
                connection.Account.Uid, guns.Length);

            connection.Send(new SC_GetCustomFormation
            {
                OGNHICHKFAD = new PBEBLABCGEP { KMPIHKFBAEP = { group } },
            });
        }
    }
}
