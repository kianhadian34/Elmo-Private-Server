using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The SimCombat (Target Study) family. The attachment grants themselves live in <c>StageResultHandler</c> — they
    /// belong to the clear, not to the claim ack (P334).
    /// </summary>
    public sealed class SimCombatHandler : SimCombatHandlerBase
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
        /// `CS_SimCombatWeaponModAssignedDrop` (20066) — the client's **acknowledgement** that it received the drop list
        /// for a Target Study clear (P334).
        /// </summary>
        /// <remarks>
        /// This used to be the grant path: the server rolled the attachments here and pushed `SC_NewGunWeaponMod` for
        /// each. Retail does it the other way round — the mods are announced **at the clear**, inside
        /// `SC_StageResult`'s drop list (`relate` = the granted mod id), and this message is the receipt:
        /// `tools/captures/steam3.0-target-study-clear.pcap` shows 20066 arriving after the result, answered with an
        /// empty 20067, granting nothing. Keeping the grant here is what left the result screen with no attachment
        /// tiles and made the mods appear only on a later login.
        /// <para>
        /// What it *does* carry is the preparation dialog's selection: `HDABMJHKFIE` (field 3) is a **suit plan id**,
        /// recorded here and applied to the next package this account opens (P339). It is not a set id — a set belongs
        /// to the definitions in a stage's package, so nothing filters the pool. `OMCNCBCGMEB` (field 2, `41`)
        /// remains unidentified and is still ignored.
        /// </para>
        /// </remarks>
        public override void HandleSimCombatWeaponModAssignedDrop(
            CS_SimCombatWeaponModAssignedDrop request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;

            // The selector arrives a moment before CS_Raid (measured, p339-server.log), so recording it here is what
            // makes the raid's package honour the dialog choice.
            if (request.HDABMJHKFIE != 0)
            {
                SuitPlanPowers.Select(uid, request.HDABMJHKFIE);

                uint[] powers = SuitPlanPowers.PowersFor(request.HDABMJHKFIE);
                Log.Information(
                    "SimCombatWeaponModAssignedDrop: uid {Uid} stage {Stage} selected suit plan {Plan} -> power [{Powers}] {Known} (OMCNCBCGMEB {Other})",
                    uid, request.StageId, request.HDABMJHKFIE, string.Join(",", powers),
                    powers.Length == 0 ? "UNMAPPED (fallback applies)" : "", request.OMCNCBCGMEB);
            }
            else
            {
                Log.Information("SimCombatWeaponModAssignedDrop: uid {Uid} stage {Stage} acknowledged the drop list (no suit plan selected)",
                    uid, request.StageId);
            }

            // Retail answers 0 B, and omitting the reply leaves the request unpaired.
            connection.Send(new SC_SimCombatWeaponModAssignedDrop());
        }

    }
}
