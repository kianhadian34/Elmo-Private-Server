using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Services;
using ElmoSimulator.GameServer.Extensions;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Builds the Target Study (SimCombat) drop package — one clear or a raid of several (P338).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Shape decoded from `tools/captures/steam3.0-target-study-clear.pcap`: `drop_type 2` (DropPackage) carries
    /// `{item_id, item_num 1, relate}` for every attachment, plus one ordinary item; `drop_type 7` goes out
    /// present-but-empty. Each attachment is created and announced with `SC_NewGunWeaponMod` **before** the caller's
    /// reply. Retail's payload also has `{item_id, item_num 1, tran_items {8307: n}}` rows for attachments it calls
    /// duplicates; this server does not emit them (P342 — see <see cref="Build"/>).
    /// </para>
    /// <para>
    /// A raid is the same package scaled by the number of clears, not a different message: `SC_Raid.drops` is the same
    /// `StageTotalDrop`, so N clears simply contribute N x <see cref="DropsPerClear"/> rolls to one package.
    /// </para>
    /// </remarks>
    public static class TargetStudyDropBuilder
    {
        /// <summary>
        /// Attachments rolled per clear — **16 observed on mission VIII** (`27108`), the only mission anyone has captured
        /// a clear for. An observation, not a rule.
        /// </summary>
        public const int DropsPerClear = 16;

        /// <summary>One ordinary item in the same package group, `item_id 300003`, on every captured clear.</summary>
        private const uint OrdinaryDropItemId = 300003;

        /// <summary>`UserDropCache.CIPFHAHNMBM`: **240 = `Stage_Weapon_Mod`**, the value retail sends on these entries.</summary>
        private const FMMNODBGEJC DropSource = FMMNODBGEJC.StageWeaponMod;

        /// <summary>
        /// One `StageTotalDrop` for `clears` Target Study clears, granting and announcing every rolled attachment.
        /// </summary>
        /// <remarks>
        /// **Every roll is kept, including two identical ones.** There is no duplicate attachment in this game: an
        /// attachment is an *instance*, and a second roll of the same definition is a second attachment even when its
        /// stats land on the same values (P342, operator's rule). Before P342 the identity used here was
        /// `(definition, suit)`, and `suit` is always `0` on a drop, so it degenerated to the definition id alone —
        /// with 42 definitions in the pool and most of them already owned, 10-14 of each 16 rolls were declared
        /// "duplicates" and replaced by a `tran_items { 8307: n }` chip for Focusing Crystals that **nothing ever
        /// granted**. Both the chip and the branch are gone.
        /// </remarks>
        public static StageTotalDrop Build(
            Connection connection, IWeaponModService weaponModService, uint stageId, int clears)
        {
            if (clears < 1) clears = 1;

            uint uid = connection.Account!.Uid;

            // **The preparation dialog's suit plan decides the set effect of every drop it can affect** (reverted in P353
            // at the operator's instruction: pick Burn, get Burn). P351 drew the power per drop from 1..16 to widen the
            // inventory, and the operator rejected it -- a mission is run to raise ONE set, so a clear must not scatter
            // across all sixteen.
            //
            // P350's family rule still applies: a family's secondary slot (slot 54 / set 541, the muzzles) carries no set
            // effect at all and gets power 0.
            uint planPower = SuitPlanPowers.EffectivePower(uid);

            List<UserDropCache> attachments = [];
            int kept = 0;
            int lockedCount = 0;
            int withoutPower = 0;
            Dictionary<string, int> mixes = [];
            Dictionary<uint, int> powers = [];

            for (int i = 0; i < DropsPerClear * clears; i++)
            {
                uint stc = TargetStudyPools.Roll(stageId);
                if (stc == 0) break;

                // The plan's set effect for every family that carries one; none for a secondary slot (P350).
                // **The selected suit plan's set effect on every drop** (operator's decision, reverting the P357
                // experiment). Selecting Burn Boost drops Burn Boost only; a secondary slot carries no set effect (P350).
                //
                // P357 had made this uniform-random 1..16 to widen what the Lock Plan dialog lists, because that list
                // is a snapshot of the power values present in `SC_GunWeaponMods` (P359: solved -- membership is fixed
                // once per session, the counts are live). The spread was withdrawn in P360 as well: the capture that
                // appeared to show retail drawing per drop is a duplicate announcement (six messages, four instances),
                // so plan-pinned is retail behaviour. Do not reintroduce a random power to widen the dialog.
                uint dropPowerId = TargetStudyPools.CarriesSetEffect(stc) ? planPower : 0;

                AttachmentRolls.Roll roll = AttachmentRolls.Next(stc, dropPowerId);

                // A family's secondary slot carries no set effect at all (P350): retail's muzzles (slot 54 / set 541)
                // have `suit_power_id` absent on 292 of 292, while sights (slot 53) span the whole 1-16 range. Stamping
                // the chosen power on every drop gave muzzles a Burn effect they can never have, and the lock plan --
                // keyed by power -- then matched them and locked them.
                uint dropPower = dropPowerId;
                if (dropPower != 0) powers[dropPower] = powers.TryGetValue(dropPower, out int n) ? n + 1 : 1;
                if (dropPower == 0) withoutPower++;

                // The lock state is **decided here** and travels in `exp` (f6): 1 = locked, 2 = unlocked. The client
                // does not evaluate the plan for a grant (P347c) -- it renders what the field says, which is why five
                // plan shapes and both switch values changed nothing while every drop carried 2.
                bool locked = ModLockPlans.ShouldLock(uid, dropPower, roll.Locked);

                WeaponModEntity entity = new()
                {
                    WeaponModId = stc,
                    Uid = roll.Locked,
                    Level = 0,
                    Field5 = dropPower,
                    Field6 = locked ? AttachmentRolls.LockedExp : AttachmentRolls.UnlockedExp,
                    Field7 = roll.Suit,
                };

                weaponModService.AddWeaponMod(uid, entity);
                connection.Send(new SC_NewGunWeaponMod { Mod = entity.ToProtoWeaponMod() });
                attachments.Add(new UserDropCache { ItemId = stc, ItemNum = 1, Relate = entity.Id });
                string mix = AttachmentRolls.Describe(roll.Locked);
                mixes[mix] = mixes.TryGetValue(mix, out int seen) ? seen + 1 : 1;
                if (locked) lockedCount++;
                kept++;
            }

            attachments.Add(new UserDropCache { ItemId = OrdinaryDropItemId, ItemNum = 1, CIPFHAHNMBM = DropSource });

            // Message fields are null until assigned: `total.Drop` must be constructed, not just read.
            StageDrop package = new();
            package.DropCache.Add(new StageDrop.Types.DropCache
            {
                DropType = StageDrop.Types.DropType.DropPackage,
                Cache = { attachments },
            });
            package.DropCache.Add(new StageDrop.Types.DropCache
            {
                DropType = StageDrop.Types.DropType.ExtraDropPackage,
            });

            Log.Information(
                "TargetStudyDrops: stage {Stage} x{Clears} -> {Kept} kept (every roll, no duplicates); {Locked} locked by plan; {NoPower} without set effect; {Count} entr(ies); suit power {Power} ({Effect})",
                stageId, clears, kept, lockedCount, withoutPower, attachments.Count, planPower,
                SuitPlanPowers.EffectFor(planPower) ?? "unnamed");

            // The set-effect spread and the attribute mix, so a clear is measurable from the log instead of by eye
            // (P348/P351). Each block is guarded on its own collection: a clear whose every roll is a secondary slot
            // records no `powers` entry at all, and a clear with no rolls records neither.
            if (powers.Count > 0)
                Log.Information("TargetStudyDrops: set effects {Powers}",
                    string.Join(", ", powers.OrderBy(p => p.Key).Select(p => $"power {p.Key}x{p.Value}")));

            if (mixes.Count > 0)
                Log.Information("TargetStudyDrops: attribute mixes {Mixes}",
                    string.Join(", ", mixes.OrderByDescending(p => p.Value).Take(6).Select(p => $"{{{p.Key}}}x{p.Value}")));

            return new StageTotalDrop { Drop = package };
        }
    }
}
