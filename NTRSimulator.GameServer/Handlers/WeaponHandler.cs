using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Database.Core;
using NTRSimulator.Database.Entities;
using Serilog;

namespace NTRSimulator.GameServer.Handlers
{
    /// <summary>
    /// Weapon-level messages. The attachment family is split across three generated bases by the proto service
    /// definition, and this is the one that owns <c>CS_WeaponModPolarityRollBack</c> — *Restore* on the calibration
    /// dialog — so the undo for a calibration lives here rather than beside the calibrate handler (P367).
    /// </summary>
    public sealed class WeaponHandler(NTRSimulatorDbContext db) : WeaponHandlerBase
    {
        public override void HandleUnlockAllWeaponAndModSkin(CS_UnlockAllWeaponAndModSkin request, Connection connection)
        {
            SC_UnlockAllWeaponAndModSkin response = new SC_UnlockAllWeaponAndModSkin();
            response.LPCGGDAMJNK.AddRange(request.LPCGGDAMJNK);
            response.PDNBPIJGLJJ.AddRange(request.PDNBPIJGLJJ);
            connection.Send(response);
        }

        /// <summary>
        /// **Restore** on the calibration-success dialog: put the attachment's previous calibration vector back.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Retail sends `CS_WeaponModPolarityRollBack` (11077) as `{ id }` — no values, because the client never held
        /// the old vector — and answers with an **empty** `SC_WeaponModPolarityRollBack` (11078, 0 bytes in
        /// `steam3.0-calibration-polarization.pcap`). The undo therefore lives server-side, which is what
        /// `WeaponModEntity.PreviousSuit` is for (P367).
        /// </para>
        /// <para>
        /// Always answered, even when the attachment is unknown or has nothing to restore: silence is the spinner the
        /// operator hit on this exact button.
        /// </para>
        /// </remarks>
        public override void HandleWeaponModPolarityRollBack(CS_WeaponModPolarityRollBack request, Connection connection)
        {
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;

                WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                    candidate.Id == request.FNKBBPNGFBC && candidate.Account.Uid == uid);

                if (mod is null)
                {
                    Log.Warning("WeaponModPolarityRollBack: uid {Uid} owns no attachment {Mod}", uid, request.FNKBBPNGFBC);
                }
                else
                {
                    Log.Information("WeaponModPolarityRollBack: attachment {Mod} suit {Old} -> {Restored}",
                        mod.Id, mod.Field7, mod.PreviousSuit);

                    mod.Field7 = mod.PreviousSuit;
                    mod.PreviousSuit = 0;
                    db.SaveChanges();
                }
            }

            connection.Send(new SC_WeaponModPolarityRollBack());
        }

    }
}
