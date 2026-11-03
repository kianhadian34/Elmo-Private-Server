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
    /// <b>Solved in P366: the node is not clickable, so the server performs the activation.</b> The client refuses
    /// the Common Key node with "Must unlock all previous nodes" no matter what the doll's state is, and the check is
    /// in protected IL2CPP code (Phases 258/259). But the <i>rule</i> is not a mystery any more: retail's completed
    /// dolls carry the key node <b>active</b> (1048 is 14/14, mask 16383; 1069 is 13/13, mask 8191), alongside
    /// `is_get_public_talent_skill_item` (f44) and `is_all_talnet_unlock` (f47). So on the doll's behalf this class
    /// activates the Common Key node the moment the spine is complete, then sets f44 and f47 and leaves the key in the
    /// account list. Field 47 is what paints the node as claimed — measured in game: a doll with the mask bit and f44
    /// but without f47 still rendered "Must unlock all previous nodes" (2026-11-01).
    /// </para>
    /// <para>
    /// What this is <b>not</b>: the old blanket grant. Nothing is claimed until every spine node (PointType 1 and 3)
    /// is active, and a doll with an incomplete tree has f44 and f47 cleared, so her key node stays locked and her
    /// key is absent from the Key Regulation belt. Do not move the grant back to login for every doll.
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

        /// <summary>`SquadTalentGroupData.PointType` of the node that grants the Common (Universal) Key.</summary>
        public const uint CommonKeyPointType = 4;

        /// <summary>`SquadTalentGroupData.PointType` of the node that grants the Expansion (Peak) Key.</summary>
        public const uint ExpansionKeyPointType = 6;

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

            List<SquadTalentGroupData> nodes = tables.GetTable<SquadTalentGroupData>()
                .Where(row => row.SquadTalentTreeGroup / 1000 == talentGun.SquadTalentTreeId)
                .ToList();

            if (nodes.Count == 0) return false;

            // The spine is every node that is not a key node: PointType 1 and 3 are the enhancement nodes, 4 is the
            // Common (Universal) Key node and 6 the Expansion (Peak) Key node.
            bool spineComplete = nodes
                .Where(node => node.PointType != CommonKeyPointType && node.PointType != ExpansionKeyPointType)
                .All(node => gun.TalentTree.TryGetValue((ulong)node.PointId, out uint nodeLevel) && nodeLevel > 0);

            if (spineComplete)
            {
                // Retail's completed dolls carry the Common Key node ACTIVE — 1048 is 14/14 (mask 16383) and 1069 is
                // 13/13 (mask 8191) — together with `is_get_public_talent_skill_item` (f44) and `is_all_talnet_unlock`
                // (f47). The client refuses the player's click on that node ("Must unlock all previous nodes", an
                // unreadable IL2CPP check, Phases 258/259), so the server performs the activation the rule entitles
                // the doll to and sends the state retail reaches: node active in the mask, key claimed, completion
                // flag set. Field 47 is what actually paints the node as claimed — verified in game 2026-11-01 with a
                // doll that had the mask bit and f44 but not f47, and stayed locked (P366).
                foreach (SquadTalentGroupData node in nodes.Where(node => node.PointType == CommonKeyPointType))
                {
                    if (gun.TalentTree.TryGetValue((ulong)node.PointId, out uint nodeLevel) && nodeLevel > 0) continue;

                    Dictionary<ulong, uint> withKeyNode = new(gun.TalentTree) { [(ulong)node.PointId] = 1 };
                    gun.TalentTree = withKeyNode;
                    changed = true;
                }

                if (!gun.IsGetPublicTalentSkillItem && CommonKey(tables, gun.GunId) is not null)
                {
                    gun.IsGetPublicTalentSkillItem = true;
                    changed = true;
                }

                if (!gun.IsAllTalentUnlock)
                {
                    gun.IsAllTalentUnlock = true;
                    changed = true;
                }
            }
            else
            {
                // An incomplete spine owns no key and is not a completed tree. Clearing these is what keeps a fresh
                // doll honest: before P366 every doll carried f44 from login, which made `#-02` read "Claimed" on
                // dolls that had never unlocked a single node.
                if (gun.IsGetPublicTalentSkillItem)
                {
                    gun.IsGetPublicTalentSkillItem = false;
                    changed = true;
                }

                if (gun.IsAllTalentUnlock)
                {
                    gun.IsAllTalentUnlock = false;
                    changed = true;
                }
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

        /// <summary>
        /// The doll-independent identity of a key instance, used to store its evolution state.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A key's wire instance id embeds the doll that holds it (<see cref="InstanceId"/>), because that id is what
        /// routes a level-up request back to a gun. But the key itself is an account-level item — the player moves it
        /// between dolls — so its <b>evolution must not live under the doll-scoped id</b>. Storing it there is the bug
        /// this replaces: evolving a key on doll A then installing it on doll B minted a fresh id, and the state read
        /// back as zero, resetting the key to default.
        /// </para>
        /// <para>
        /// Clearing bits 20-51 removes the doll id and leaves <c>high | keyId</c>, which is stable across dolls. The
        /// high half (0xB0.. Common, 0xB1.. Expansion) keeps the two families apart.
        /// </para>
        /// </remarks>
        public static ulong StateId(ulong instanceId) => instanceId & ~((ulong)0xFFFFFFFFUL << 20);

        /// <summary>
        /// The wire instance id a key's stored state should be read from and written to.
        /// </summary>
        public static ulong StateIdOf(uint gunId, uint keyId, ulong high) => StateId(InstanceId(gunId, keyId, high));

        /// <summary>
        /// Moves a key's stored evolution from whichever doll last held it onto <paramref name="target"/>.
        /// </summary>
        /// <param name="guns">Every doll on the account.</param>
        /// <param name="target">The doll the key is being installed on.</param>
        /// <param name="instanceId">The instance id the client used for the install.</param>
        /// <param name="keyId">The key being installed.</param>
        /// <returns><c>true</c> when any doll's record changed and needs saving.</returns>
        /// <remarks>
        /// The source doll is found by matching the canonical state id, or the wire id that doll would have minted for
        /// the same key — which is the pre-fix way the state was stored, so existing saves migrate on first install
        /// rather than losing what the player already paid for.
        /// </remarks>
        public static bool TransferState(List<GunEntity> guns, GunEntity target, ulong instanceId, uint keyId)
        {
            ulong stateId = StateId(instanceId);

            if (target.KeyStates.TryGetValue(stateId, out ulong present) && present != 0) return false;

            ulong high = instanceId & ~(((ulong)0xFFFFFFFF << 20) | 0xFFFFFUL);
            ulong dollMask = (ulong)0xFFFFFFFF << 20;

            foreach (GunEntity gun in guns)
            {
                if (ReferenceEquals(gun, target)) continue;

                foreach (KeyValuePair<ulong, ulong> entry in gun.KeyStates.ToList())
                {
                    if (entry.Value == 0) continue;

                    // Either already canonical, or a doll-scoped id for the SAME key in the same family — which is
                    // how every save written before the canonical id existed is stored, whatever doll evolved it.
                    bool canonical = (entry.Key & ~dollMask) == stateId;
                    bool legacy = (entry.Key & 0xFFFFFUL) == ((ulong)keyId & 0xFFFFFUL)
                                  && (entry.Key & high) == high;

                    if (!canonical && !legacy) continue;

                    target.KeyStates = new Dictionary<ulong, ulong>(target.KeyStates) { [stateId] = entry.Value };

                    Dictionary<ulong, ulong> cleared = new(gun.KeyStates);
                    cleared.Remove(entry.Key);

                    gun.KeyStates = cleared;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Moves every installed key's evolution onto the doll it is actually installed on.
        /// </summary>
        /// <remarks>
        /// Runs on the key-list request, which the client makes on login, so a save left split by the old doll-scoped
        /// storage heals itself instead of staying broken until the player reinstalls the key by hand.
        /// </remarks>
        public static bool HealInstalledKeyStates(List<GunEntity> guns)
        {
            bool changed = false;

            foreach (GunEntity gun in guns)
            {
                for (int slot = 0; slot < gun.PublicTalentSkillItems.Length; slot++)
                {
                    uint keyId = gun.PublicTalentSkillItems[slot];

                    if (keyId == 0 || slot >= gun.PublicTalentSkillItemsUid.Length) continue;

                    ulong instanceId = gun.PublicTalentSkillItemsUid[slot];
                    if (instanceId == 0) continue;

                    if (StateOn(gun, instanceId) != 0) continue;

                    if (TransferState(guns, gun, instanceId, keyId)) changed = true;
                }
            }

            return changed;
        }

        /// <summary>The state for one key as recorded on a single doll, 0 when it holds none.</summary>
        public static ulong StateOn(GunEntity gun, ulong instanceId)
        {
            if (instanceId == 0) return 0;

            if (gun.KeyStates.TryGetValue(StateId(instanceId), out ulong canonical) && canonical != 0) return canonical;
            if (gun.KeyStates.TryGetValue(instanceId, out ulong exact) && exact != 0) return exact;

            return 0;
        }

        private static bool KeyExists(ITableService tables, uint keyId, uint keyType) =>
            tables.GetTable<TalentKeyData>().Any(row => row.TalentKeyId == keyId && row.TalentKeyType == keyType);
    }
}
