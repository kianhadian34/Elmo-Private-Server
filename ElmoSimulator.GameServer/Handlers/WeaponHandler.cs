using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// Weapon-level messages. The attachment family is split across three generated bases by the proto service
    /// definition, and this is the one that owns <c>CS_WeaponModPolarityRollBack</c> — *Restore* on the calibration
    /// dialog — so the undo for a calibration lives here rather than beside the calibrate handler (P367).
    /// </summary>
    public sealed class WeaponHandler(ElmoSimulatorDbContext db) : WeaponHandlerBase
    {
        public override void HandleUnlockAllWeaponAndModSkin(CS_UnlockAllWeaponAndModSkin request, Connection connection)
        {
            SC_UnlockAllWeaponAndModSkin response = new SC_UnlockAllWeaponAndModSkin();
            response.LPCGGDAMJNK.AddRange(request.LPCGGDAMJNK);
            response.PDNBPIJGLJJ.AddRange(request.PDNBPIJGLJJ);
            connection.Send(response);
        }

        /// <summary>
        /// **Extreme Calibration** — the chip-bought upgrade on the calibration screen.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Decoded from a live click (2026-11-01 17:05:39, attachment `694`):
        /// `CS_WeaponModAdvanceEnhance` (11058) = `{ id, NOADAJNECCF: {0: 9, 1: 8, 2: 10} }` — **stat key → chips
        /// bought**. The screen's three rows (Crit Rate 10, Defense 8, Health Boost 9) map key `2 → crit`,
        /// `1 → attack`, `0 → boost`, i.e. the reverse of the vector's slot order.
        /// </para>
        /// <para>
        /// Each chip adds <see cref="AttachmentCalibration.ChipStepPoints"/> percentage points to its stat, clamped at
        /// the 200 % ceiling — the same arithmetic the client draws in green: 150 %/130 %/110 % plus 10/8/9 chips all
        /// land on 200 %. Nothing is charged yet: the message carries no item ids, so the chip stack has to be
        /// identified before a price can be taken (the currency line on that screen is 50 000 per chip).
        /// </para>
        /// </remarks>
        public override void HandleWeaponModAdvanceEnhance(CS_WeaponModAdvanceEnhance request, Connection connection)
        {
            if (connection.Account is null)
            {
                connection.Send(new SC_WeaponModAdvanceEnhance());
                return;
            }

            uint uid = connection.Account.Uid;

            WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                candidate.Id == request.Id && candidate.Account.Uid == uid);

            if (mod is null)
            {
                Log.Warning("WeaponModAdvanceEnhance: uid {Uid} owns no attachment {Mod}", uid, request.Id);
                connection.Send(new SC_WeaponModAdvanceEnhance());
                return;
            }

            ulong vector = mod.Field7;
            ulong baseRoll = mod.Uid;
            int chips = 0;

            foreach (KeyValuePair<uint, uint> purchase in request.NOADAJNECCF)
            {
                // The key is the vector's own word index, and the naming in `AttachmentRolls` reads it backwards from
                // the screen: word 0 is the attachment's THIRD row, word 2 its first. Attachment 694 settled it —
                // words [1100, 1300, 1500] render as Health Boost 110 % / Defense 130 % / Crit Rate 150 %, and the
                // same click sent keys {2: 10 (Crit), 1: 8 (Defense), 0: 9 (Health)}. So key K → word K, including
                // key 3 on a four-stat muzzle — the row the three-key switch used to drop (P369).
                int slot = purchase.Key switch { 0 => 0, 1 => 1, 2 => 2, 3 => 3, _ => -1 };

                if (slot < 0)
                {
                    Log.Warning("WeaponModAdvanceEnhance: attachment {Mod} sent unknown stat key {Key} ({Chips} chip(s))",
                        mod.Id, purchase.Key, purchase.Value);
                    continue;
                }

                // Two things climb, and the screen draws both: the **base stat** goes to its line and the
                // **multiplier** steps 10 points per chip up to 200 %.
                //
                // The base snaps to the line rather than stepping, because that is exactly what the preview shows at
                // ANY chip count: attachment 694 read "2.6 % → 5.0 %" while 5 chips were selected and again at 10,
                // and the scope read "18 → 24 / 3.3 % → 3.8 % / 3.4 % → 3.8 %" at 6/5/3. The green bar always ends
                // on the line, so a stat the player pays for is promised the line — stepping it by a fraction of the
                // range is what left the operator's scope at 23 / 3.7 instead of 24 / 3.8 % (P368).
                baseRoll = FillBase(baseRoll, slot);

                vector = AttachmentCalibration.AddPoints(vector, slot, purchase.Value * AttachmentCalibration.ChipStepPoints);
                chips += (int)purchase.Value;
            }

            ulong previous = mod.Field7;
            ulong previousBase = mod.Uid;

            mod.Uid = baseRoll;
            mod.Field7 = vector;
            mod.PreviousSuit = 0;
            db.SaveChanges();

            Log.Information(
                "WeaponModAdvanceEnhance: attachment {Mod} suit {OldSuit} -> {NewSuit}, base {OldBase} -> {NewBase} "
                + "over {Chips} chip(s) [{Buys}]",
                mod.Id, previous, vector, previousBase, baseRoll, chips,
                string.Join(",", request.NOADAJNECCF.Select(pair => $"{pair.Key}:{pair.Value}")));

            connection.Send(new SC_WeaponModAdvanceEnhance { Mod = mod.ToProtoWeaponMod() });
        }

        /// <summary>
        /// Takes one base stat of a roll to its line — the maximum value the census has ever seen for that attribute,
        /// which is the tick the calibration screen draws under each bar (P368).
        /// </summary>
        /// <param name="roll">The base roll, four words of `attribute &lt;&lt; 8 | value`.</param>
        /// <param name="slot">Word index, 0–3.</param>
        private static ulong FillBase(ulong roll, int slot)
        {
            ushort word = (ushort)((roll >> (16 * slot)) & 0xFFFF);
            uint attribute = (uint)(word >> 8);
            uint value = (uint)(word & 0xFF);

            (byte min, byte max) = AttachmentRolls.RangeOf(attribute);

            if (max == 0 || min >= max)
                return roll;

            uint raised = Math.Max(value, max);

            if (raised == value)
                return roll;

            ushort replaced = (ushort)((attribute << 8) | (raised & 0xFF));

            return (roll & ~(0xFFFFUL << (16 * slot))) | ((ulong)replaced << (16 * slot));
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
