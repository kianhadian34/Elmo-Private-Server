using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Protocol;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Services;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// The Neural Helix asks for this on open and builds each doll's talent state from it.
    ///
    /// The captured payload this used to send has the right item ids (91025 / 93007 / 91021 - the
    /// "Universal Key: Attribute" plug-ins) but GunId = 0, so the client files all three under no doll. Every
    /// doll therefore had an empty talent entry and the helix evaluated its requirements against a level of 0,
    /// which is why a level-60 doll showed "Doll reaches level 1" in red. The same ids are now emitted per doll,
    /// from the plug-ins that doll actually has equipped (Gun.PublicTalentSkillItems + their instance ids).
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

            Serilog.Log.Information(
                "PublicTalentSkillItems: uid {Uid} -> {Count} item(s) across {Dolls} doll(s)",
                connection.Account.Uid, reply.PublicSkillItems.Count,
                reply.PublicSkillItems.Select(item => item.GunId).Distinct().Count());

            connection.Send(reply);

            // Restore Neural Helix activation. `Gun.talent_tree` is persisted and comes back in `SC_Guns`, but the
            // client does not build node activation from it (verified in game: stored ids re-sent at login still
            // showed every node as "Activate Node"), and a replay pushed at login did nothing either — it arrived
            // before the client had asked for talent state. This request IS that moment: the helix asks for it on
            // open, so the replay is sent here, after the reply. Shape matches the click reply that visibly activates
            // a node: FKOIBNPGCME = [level].
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid))
            {
                foreach (KeyValuePair<ulong, uint> node in gun.TalentTree.Where(entry => entry.Value > 0))
                {
                    connection.Send(new SC_GunTalentLvUp
                    {
                        TalentId = gun.GunId,
                        GroupId = node.Key,
                        FKOIBNPGCME = { node.Value },
                    });
                }
            }
        }
    }
}
