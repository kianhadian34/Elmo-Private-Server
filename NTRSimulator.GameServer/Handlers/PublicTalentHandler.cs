using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Protocol;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Services;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// The Neural Helix screen asks for this on open and renders each doll's public talent items from it.
    /// The previous implementation replied with three items copied from a capture, all with GunId = 0, so no doll
    /// owned anything: her helix level read 0 and node requirements such as "Doll reaches level 1" failed even on a
    /// level-60 doll. The reply is now built from the dolls' own talent slots.
    /// </summary>
    public sealed class PublicTalentHandler(
        IInventoryService inventoryService) : PublicTalentHandlerBase
    {
        public override void HandlePublicTalentSkillItems(CS_PublicTalentSkillItems request, Connection connection)
        {
            if (connection.Account is null) return;

            SC_PublicTalentSkillItems reply = new();

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                for (int slot = 0; slot < gun.PublicTalentSkillItems.Length; slot++)
                {
                    uint stcId = gun.PublicTalentSkillItems[slot];
                    if (stcId == 0) continue;

                    ulong id = slot < gun.PublicTalentSkillItemsUid.Length
                        ? gun.PublicTalentSkillItemsUid[slot]
                        : 0;

                    reply.PublicSkillItems.Add(new PublicSkillItem
                    {
                        Id = id,
                        StcId = stcId,
                        GunId = gun.GunId,
                        Locked = 0,
                        MDFIDAFPBJN = false,
                    });
                }
            }

            Serilog.Log.Information("PublicTalentSkillItems: uid {Uid} -> {Count} item(s) across {Dolls} doll(s)",
                connection.Account.Uid, reply.PublicSkillItems.Count,
                reply.PublicSkillItems.Select(item => item.GunId).Distinct().Count());

            connection.Send(reply);
        }
    }
}
