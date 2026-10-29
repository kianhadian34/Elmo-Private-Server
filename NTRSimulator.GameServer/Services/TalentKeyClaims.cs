using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;

namespace NTRSimulator.GameServer.Services
{
    /// <summary>
    /// Gives a doll its Common Key once its Helix spine is complete, and its Expansion Key once that node is
    /// activated — the two states the client renders as "Claimed" and "Key claimed, will come into effect after
    /// installation".
    /// </summary>
    /// <remarks>
    /// <para>
    /// Field 43 (<c>public_talent_skill_items</c>) holds the key the doll owns, field 45 its instance id, and field
    /// 44 (<c>is_get_public_talent_skill_item</c>) is what makes the client treat the key node as <b>Claimed</b>
    /// instead of "Must unlock all previous nodes". Retail's completed dolls carry all three (1048:
    /// <c>[91030, 93013, 93011]</c>; 1069: <c>[901044, 93016, 0]</c>) and freight the same ids in the
    /// account-level <c>SC_PublicTalentSkillItems</c> list, which is why the Key Regulation belt can show them.
    /// </para>
    /// <para>
    /// <b>Deliberate deviation, chosen by the operator on 2026-10-29:</b> every owned doll receives its Common Key,
    /// regardless of how much of its tree is active. Retail grants it only once the key node is reached, but this
    /// server cannot make that node activatable — the client's own "all previous nodes" check refuses it and the
    /// check lives in protected IL2CPP code (Phases 258/259, documented dead end). Granting the key account-wide is
    /// the operator's chosen workaround: the key node then reads <b>Claimed</b>, the key is in the key belt, and the
    /// Expansion Key node behind it is reachable, which is the behaviour the player wants. The key node itself stays
    /// <b>inactive</b> in <see cref="GunEntity.TalentTree"/>, so no effect is applied and nothing is activated.
    /// Do not "restore parity" by tightening this back to a completed spine without solving the gate first.
    /// </para>
    /// <para>
    /// Neither key <i>equip</i> list is written: field 42 (<c>private_talent_skill_items</c>) and field 43
    /// (<c>public_talent_skill_items</c>) are what the client shows as <b>installed</b> in the Key Regulation ring,
    /// not as owned. An earlier revision filled both from activated nodes and silently equipped keys on the player's
    /// doll. Ownership lives in the account-level <c>SC_PublicTalentSkillItems</c> list, which
    /// <c>PublicTalentHandler</c> now builds from the table for every owned doll; installation stays the player's
    /// action and is persisted by <c>HandleLockGunPublicTalentItem</c>.
    /// </para>
    /// </remarks>
    public static class TalentKeyClaims
    {
        private const uint CommonKeyBase = 900000;
        private const uint ExpansionKeyBase = 920000;

        /// <summary>
        /// Applies the claims the doll has earned. Idempotent; returns <c>true</c> when it changed the doll so the
        /// caller can save.
        /// </summary>
        public static bool Apply(ITableService tables, GunEntity gun)
        {
            SquadTalentGunData? talentGun = tables.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is null || talentGun.SquadTalentTreeId == 0) return false;

            bool changed = false;

            // Common Key: every owned doll has it OBTAINED, never equipped. Field 43 is the equip list, so it is
            // left untouched here; the key reaches the player's key inventory through the account-level
            // `SC_PublicTalentSkillItems` list, which PublicTalentHandler builds from the table for every doll.
            if (CommonKey(tables, gun.GunId) is not null && !gun.IsGetPublicTalentSkillItem)
            {
                gun.IsGetPublicTalentSkillItem = true;
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// The doll's Common Key id, or <c>null</c> when the table has none for it. Used by every place that builds
        /// a doll record, so a freshly pulled doll shows its key immediately instead of after the next login.
        /// </summary>
        public static uint? CommonKey(ITableService tables, uint gunId)
        {
            uint keyId = CommonKeyBase + gunId;
            return KeyExists(tables, keyId, 2) ? keyId : null;
        }

        /// <summary>The doll's Expansion Key id, or <c>null</c> when the table has none for it.</summary>
        public static uint? ExpansionKey(ITableService tables, uint gunId)
        {
            uint keyId = ExpansionKeyBase + gunId;
            return KeyExists(tables, keyId, 3) ? keyId : null;
        }

        /// <summary>True when the doll has an active node of the given point type (e.g. 6 = Expansion Key node).</summary>
        public static bool HasActiveNodeOfType(ITableService tables, GunEntity gun, uint pointType)
        {
            SquadTalentGunData? talentGun = tables.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is null || talentGun.SquadTalentTreeId == 0) return false;

            foreach (SquadTalentGroupData node in tables.GetTable<SquadTalentGroupData>()
                         .Where(row => row.SquadTalentTreeGroup / 1000 == talentGun.SquadTalentTreeId && row.PointType == pointType))
            {
                if (gun.TalentTree.TryGetValue((ulong)node.PointId, out uint level) && level > 0) return true;
            }

            return false;
        }

        /// <summary>
        /// True when <paramref name="keyId"/> is one of this doll's Fixed Keys (talent key type 1).
        /// </summary>
        /// <remarks>
        /// The client's install UI does not enforce slot categories: it sent the doll's Expansion Key
        /// (<c>921017</c>, type 3) through <c>CS_GunPrivateTalentSkillItemBelong2</c>, which is the Fixed Key
        /// message, and a naive server stores it in field 42 where it renders in an Exclusive Key slot. The id
        /// arithmetic is <c>200000 + (dollId % 100)·100 + slot</c>, so the owner is recovered by division.
        /// </remarks>
        public static bool IsFixedKeyOf(ITableService tables, uint gunId, uint keyId)
        {
            // The client routes the Expansion (Peak) Key down this same private path when the player targets a
            // per-doll slot — observed live: `{ gunId 1017, privateTalentSkillItemId 921017 }`. Refusing it made
            // the UI report "Installed Successfully" while the slot stayed empty, because the client does not
            // check the echoed slots. So this accepts any key that belongs to THIS doll: its fixed keys, or its
            // expansion key. Cross-doll keys are still refused.
            if (keyId == ExpansionKeyBase + gunId && KeyExists(tables, keyId, 3)) return true;

            if (keyId / 100 != 2000 + (gunId % 100)) return false;

            return KeyExists(tables, keyId, 1);
        }

        /// <summary>The <c>TalentKeyType</c> of a key id: 1 Fixed, 2 Common, 3 Expansion; <c>null</c> if unknown.</summary>
        public static uint? KeyType(ITableService tables, uint keyId) =>
            tables.GetTable<TalentKeyData>().FirstOrDefault(row => row.TalentKeyId == keyId)?.TalentKeyType;

        /// <summary>
        /// True when <paramref name="keyId"/> is this doll's Common Key (type 2) or Expansion Key (type 3) — the
        /// only keys that may occupy a public slot.
        /// </summary>
        public static bool IsPublicKeyOf(ITableService tables, uint gunId, uint keyId)
        {
            // Common (Universal) keys are UNIVERSAL: any doll can install any of them, regardless of which doll's
            // Helix granted it. Retail proves it — doll 1069 carries `901044` in its public slots, and that id is
            // `900000 + 1044`, i.e. another doll's Common Key (steam6/steam9 captures). Fixed and Peak keys are the
            // opposite: they are bound to one doll and are refused elsewhere.
            //
            // Peak keys (type 3) are deliberately not accepted here — they live in field 52 and are installed
            // through the private message; accepting them here let an Expansion Key occupy a Common Key slot.
            return KeyExists(tables, keyId, 2);
        }

        /// <summary>
        /// The doll's Peak (Expansion) Key id when its Expansion Key node is active, else <c>null</c>. Field 52
        /// carries this; it is derived from the tree rather than stored, so it can never disagree with the node.
        /// </summary>
        public static uint? PeakKey(ITableService tables, GunEntity gun)
        {
            // Only while the player has it INSTALLED: the node grants the key, the ring holds it. Deriving it from
            // the node alone made it impossible to uninstall — it came back on every login.
            if (!gun.IsPeakTalentKeyInstalled) return null;

            if (ExpansionKey(tables, gun.GunId) is not uint key) return null;

            return HasActiveNodeOfType(tables, gun, 6) ? key : null;
        }

        /// <summary>Stable instance id for a key, in the shape retail uses for field 45.</summary>
        public static ulong InstanceId(uint gunId, uint keyId, ulong high) =>
            high | ((ulong)gunId << 20) | (keyId & 0xFFFFFUL);

        private static bool KeyExists(ITableService tables, uint keyId, uint keyType) =>
            tables.GetTable<TalentKeyData>().Any(row => row.TalentKeyId == keyId && row.TalentKeyType == keyType);
    }
}
