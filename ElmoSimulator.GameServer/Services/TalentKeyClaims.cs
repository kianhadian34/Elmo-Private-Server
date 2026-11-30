using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using Serilog;

namespace ElmoSimulator.GameServer.Services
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
        /// The id a key's evolution is stored under: the <b>key id alone</b>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Neither the doll nor the full wire id can key this. The wire id embeds the doll that <b>minted</b> the key,
        /// and the client keeps sending that id after the key is installed on a different doll — so routing by it put
        /// the evolution on the minting doll (Groza accumulated a partial word while the key sat on Soppo). The key id
        /// itself never changes, is unique across the Common (901xxx) and Affinity (911xxx) families, and is exactly
        /// what the panel is asking about.
        /// </para>
        /// </remarks>
        public static ulong StateId(ulong instanceId) => instanceId & 0xFFFFFUL;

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

            ulong dollMask = (ulong)0xFFFFFFFF << 20;

            foreach (GunEntity gun in guns)
            {
                if (ReferenceEquals(gun, target)) continue;

                // Prefer the richest value: a stale partial word on another doll must not win over the real one.
                KeyValuePair<ulong, ulong>? best = null;

                foreach (KeyValuePair<ulong, ulong> entry in gun.KeyStates)
                {
                    if (entry.Value == 0) continue;

                    bool sameKey = (entry.Key & 0xFFFFFUL) == ((ulong)keyId & 0xFFFFFUL)
                                   || (entry.Key & ~dollMask) == (instanceId & ~dollMask)
                                   || entry.Key == instanceId;

                    if (!sameKey) continue;

                    if (best is null || entry.Value > best.Value.Value) best = entry;
                }

                if (best is not { } found) continue;

                target.KeyStates = new Dictionary<ulong, ulong>(target.KeyStates) { [stateId] = found.Value };

                Dictionary<ulong, ulong> cleared = new(gun.KeyStates);
                cleared.Remove(found.Key);

                gun.KeyStates = cleared;
                return true;
            }

            return false;
        }

        /// <summary>
        /// The doll a key is actually installed on, which is not always the doll its wire id names.
        /// </summary>
        /// <remarks>
        /// The wire id embeds whichever doll minted the key and the client keeps sending it after the key moves, so
        /// decoding the doll out of it routes level-ups to the wrong record. Look for the key in a ring slot first and
        /// only fall back to the decoded id.
        /// </remarks>
        public static GunEntity? ResolveHolder(List<GunEntity> guns, ulong instanceId, uint keyId, uint fallbackGunId)
        {
            GunEntity? holder = guns.FirstOrDefault(gun =>
                gun.PublicTalentSkillItems.Contains(keyId) &&
                (gun.PublicTalentSkillItemsUid.Contains(instanceId) || StateOn(gun, instanceId) != 0));

            return holder ?? guns.FirstOrDefault(gun => gun.GunId == fallbackGunId);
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

            // Keyed by key id — stable no matter which doll holds the key or minted its wire id.
            if (gun.KeyStates.TryGetValue(StateId(instanceId), out ulong byKey) && byKey != 0) return byKey;

            // Older shapes: doll-independent id, then the raw doll-scoped id.
            if (gun.KeyStates.TryGetValue(instanceId & ~((ulong)0xFFFFFFFF << 20), out ulong canonical) && canonical != 0)
            {
                return canonical;
            }

            return gun.KeyStates.TryGetValue(instanceId, out ulong exact) ? exact : 0;
        }

        /// <summary>
        /// The richest evolution word recorded for a key anywhere on the account.
        /// </summary>
        /// <remarks>
        /// One key has one evolution, but the store is per doll, so a save can end up holding several copies for the
        /// same key — typically a full word on the doll that last evolved it and a stale partial on another. Taking the
        /// richest makes the panel correct no matter which copy is where, and the level-up path trims the rest.
        /// </remarks>
        public static ulong StateAcross(List<GunEntity> guns, ulong instanceId)
        {
            ulong best = 0;

            foreach (GunEntity gun in guns)
            {
                ulong local = StateOn(gun, instanceId);
                if (local > best) best = local;
            }

            return best;
        }

        private static bool KeyExists(ITableService tables, uint keyId, uint keyType) =>
            tables.GetTable<TalentKeyData>().Any(row => row.TalentKeyId == keyId && row.TalentKeyType == keyType);

        /// <summary>
        /// How many times retail lists an installed **Expansion (Peak)** key's skill in `f12`. Measured at 2 on all
        /// four keyed units of the 3.0 battle fixture, with `f52` absent on every one of them (P476).
        /// </summary>
        /// <remarks>
        /// The duplication is <b>structural, not per-account</b>: four dolls of four different elements carry their own
        /// `<dollId>0908` skill exactly twice while `f42` holds only their three fixed keys and `f52` is not sent at
        /// all — so the second entry cannot be the same key arriving from the fixed ring, and it is not gated on
        /// `f52`. The most likely reading is that the Expansion ring and the Peak ring both resolve to
        /// `920000 + dollId` and the client concatenates both lists; that is a hypothesis, not a measurement, and the
        /// count lives here so a future phase can change it in one place.
        ///
        /// A doll with <b>two</b> Expansion keys (an operator-confirmed edge case, rare) would send the same skill
        /// twice as well, because both keys resolve through the same `TalentKeyData` row. The record therefore
        /// cannot distinguish the two cases, and this server's account model — one boolean and one derived key id —
        /// cannot represent two anyway. Recorded as open in the audit, not silently modelled.
        /// </remarks>
        private const int ExpansionKeySkillRepeats = 2;

        /// <summary>
        /// The skill ids of **every installed key**, in retail's order, already varint-encoded — what the camp
        /// record's skills block carries in `f12` after the `10000002` constant.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Measured on four retail units (P472 for the fixed ring, P476 for the whole shape).** The order is
        /// fixed keys (`f42`, ring order) → the Expansion key twice → the Common ring (`f43`, ring order), and every
        /// entry is `TalentKeyBattleSkillData[<key>].BattleSkillId`. Doll 1013, 3.0 fixture:
        /// </para>
        /// <code>
        /// f42 = 201301, 201304, 201302        f43 = 901054, 901027, 901069
        /// f12 = 10000002, 10130901, 10130906, 10130905,   ← the three fixed keys
        ///                10130908, 10130908,              ← the Expansion key (921013), twice
        ///                10540907, 10270907, 10690907     ← the three Common keys of f43, in order
        /// </code>
        /// <para>
        /// All four units follow it exactly (1035, 1013, 1056, 1042) — the `907` ids are the keys of other dolls,
        /// because a Common Key is universal: `f43` holds them no matter who minted them, and the record must carry
        /// their skills for the same reason.
        /// </para>
        /// <para>
        /// <b>The key id is display state; the skill id here is what the simulation executes.</b> A key that renders
        /// perfectly and does nothing is the signature of a missing entry, not of a missing key: the core's `f42`/
        /// `f43`/`f52` paint the rings, this list makes them run.
        /// </para>
        /// <para>
        /// <b>Affinity keys never appear here.</b> The type-4 family (65 rows, `911xxx`) carries no `BattleSkillId` at
        /// all in this build — 0 of 65 have one — so an affinity key cannot contribute to `f12` by construction, and
        /// the second `908` entry is not one (P476 checked it).
        /// </para>
        /// <para>
        /// Nothing is de-duplicated: retail emits one entry per installed key, and the Expansion key twice. A
        /// repeated skill is harmless to the client and dropping one would be a record that disagrees with retail.
        /// </para>
        /// <para>
        /// <c>ELMO_KEY_SKILLS=0</c> restores the pre-P472 bare constant; <c>ELMO_KEY_SKILLS=fixed</c> restores the
        /// fixed-ring-only shape from P472. Both exist for bisection, not as features.
        /// </para>
        /// </remarks>
        public static byte[] InstalledKeySkillBytes(ITableService tables, GunEntity gun)
        {
            string mode = (Environment.GetEnvironmentVariable("ELMO_KEY_SKILLS") ?? string.Empty).Trim();

            if (mode == "0") return [];
            if (mode.Equals("fixed", StringComparison.OrdinalIgnoreCase)) return FixedKeySkillBytes(tables, gun);

            // `TalentKeyBattleSkillData` is the explicit key → battle-skill map: one row per key id (677 in this build),
            // with the skill present on 521. It agrees with `TalentKeyData.f6` on all 521 and is used here because a
            // row without a skill is then explicit rather than a sentinel zero.
            Dictionary<uint, uint> skills = tables.GetTable<TalentKeyBattleSkillData>()
                .Where(row => row.BattleSkillId != 0)
                .ToDictionary(row => row.TalentKeyId, row => row.BattleSkillId);

            List<uint> fixedSkills = [];
            foreach (uint keyId in gun.PrivateTalentSkillItems)
            {
                // No type filter: the client routes an Expansion key down the private message too (`IsFixedKeyOf`
                // accepts it), so a `921xxx` id can legitimately sit in this ring and must still resolve.
                if (keyId != 0 && skills.TryGetValue(keyId, out uint skill)) fixedSkills.Add(skill);
            }

            List<uint> expansionSkills = [];
            if (PeakKey(tables, gun) is uint expansionKey && skills.TryGetValue(expansionKey, out uint expansionSkill))
            {
                for (int repeat = 0; repeat < ExpansionKeySkillRepeats; repeat++) expansionSkills.Add(expansionSkill);
            }

            List<uint> commonSkills = [];
            foreach (uint keyId in gun.PublicTalentSkillItems)
            {
                if (keyId != 0 && skills.TryGetValue(keyId, out uint skill)) commonSkills.Add(skill);
            }

            List<uint> all = [.. fixedSkills, .. expansionSkills, .. commonSkills];

            if (all.Count == 0) return [];

            Log.Information(
                "StageInto: f12 keys — gun {Gun} fixed[{Fixed}] expansion[{Expansion}] common[{Common}] -> [{All}]",
                gun.GunId,
                string.Join(",", fixedSkills),
                expansionSkills.Count == 0 ? string.Empty : $"{expansionSkills[0]} x{expansionSkills.Count}",
                string.Join(",", commonSkills),
                string.Join(",", all));

            List<byte> bytes = [];
            foreach (uint skill in all) bytes.AddRange(Varint(skill));

            return [.. bytes];
        }

        /// <summary>
        /// The skill ids of a doll's installed **fixed** keys only, in ring order — the P472 shape, kept as the
        /// `ELMO_KEY_SKILLS=fixed` bisection path and as the record of what was measured first.
        /// </summary>
        /// <remarks>
        /// Measured on four retail units (P472): doll 1035 with keys `203505 / 203502 / 203504` sends
        /// `f12 = 10000002, 10050904, 10050905, 10050902, …`, and those three ids are exactly
        /// `TalentKeyData[<key>].BattleSkillId`. It is <b>not</b> what retail sends in full — see
        /// <see cref="InstalledKeySkillBytes"/> for the Expansion and Common entries this method omits.
        /// </remarks>
        public static byte[] FixedKeySkillBytes(ITableService tables, GunEntity gun)
        {
            if (gun.PrivateTalentSkillItems.Length == 0) return [];

            Dictionary<uint, uint> skills = tables.GetTable<TalentKeyData>()
                .Where(row => row.TalentKeyType == 1)
                .ToDictionary(row => row.TalentKeyId, row => row.BattleSkillId);

            List<byte> bytes = [];

            foreach (uint keyId in gun.PrivateTalentSkillItems)
            {
                if (keyId == 0) continue;
                if (!skills.TryGetValue(keyId, out uint skill) || skill == 0) continue;

                bytes.AddRange(Varint(skill));
            }

            return [.. bytes];
        }

        /// <summary>
        /// The skill a fixed key turns an active skill into, or <c>0</c> when the skill has no replacement.
        /// </summary>
        /// <remarks>
        /// **`ReplaceSkillData` is the table** (P473): one row per doll+skill, up to four `before → now` pairs, and the pair
        /// is chosen by the skill's own level — row `102705` maps `10270501 → [10270511, 102705111]` and
        /// `10270502 → [10270512, …]`. Retail Qiongjiu carries `10270512` and `10270712` in her skills list because her
        /// skills are levelled; this server used to send the base ids, so the client kept playing the **unmodified**
        /// skill — which is why keys `202704` (Guide to Victory) and `202705` (Common Rail) did nothing even with their
        /// skills in `f12`.
        /// <para>
        /// P532: the pair is selected by the id itself rather than by a `levelled` boolean, the table has **three**
        /// pairs (`…01 → 11`, `…02 → 12`, `…03 → 13`) and a level-3 id (`10270403`) is now a normal member of a
        /// fortified doll's list.
        /// </para>
        /// <para>
        /// **Row selection (P532).** `ReplaceSkillData.id` is `gunId*100 + line`, which is exactly `skill / 100`, so
        /// the row whose id matches is authoritative: `10270502` belongs to row `102705`, not to the cross-line row
        /// `102701` that also lists it. Before this rule the first row in file order won — for Qiongjiu that was
        /// `102701`, whose `now` list is `[10270511, 10270510]`, so the module sent was `10270510` instead of retail's
        /// `102705111`, and for Groza (`1017`) the same mechanism replaced her line-5 skill `10170501` with **doll
        /// 1005's `10080501`** because a header-shaped row (`id = 5`) precedes hers. Rows with an id below `100000`
        /// cannot be a doll+line id and are skipped outright; a row with no exact match is still used, so dolls whose
        /// table packs several lines into one row (1066, 1055) keep their mapping.
        /// </para>
        /// </remarks>
        public static uint ReplacementSkill(ITableService tables, uint skill, IReadOnlySet<uint> groups) =>
            Lookup(tables, skill, groups).Skill;

        /// <summary>
        /// The `ReplaceSkillData` rows a doll's **installed fixed keys** own — `TalentKeyData.f14`, one per key.
        /// </summary>
        /// <remarks>
        /// P533: the substitution is a key's doing, so it must be gated on the key being installed. 60 of the 402 fixed
        /// keys carry `f14` (all of them `f13 = 1`, the "replaces a skill" flag) and **every other key family is empty**
        /// — no Common, Expansion or affinity key names a `ReplaceSkillData` row, so the fixed ring (`Gun.f42`) is the
        /// whole gate. A keyless doll keeps her plain skills: `…0502`, never the key-modified `…0512`.
        /// </remarks>
        public static IReadOnlySet<uint> ReplacementGroups(ITableService tables, GunEntity gun)
        {
            HashSet<uint> groups = [];

            if (gun.PrivateTalentSkillItems.Length == 0) return groups;

            Dictionary<uint, uint> owned = tables.GetTable<TalentKeyData>()
                .Where(row => row.TalentKeyType == 1 && row.NJKMAMOIMHG != 0)
                .ToDictionary(row => row.TalentKeyId, row => row.NJKMAMOIMHG);

            foreach (uint key in gun.PrivateTalentSkillItems)
            {
                if (key != 0 && owned.TryGetValue(key, out uint group)) groups.Add(group);
            }

            return groups;
        }

        /// <summary>Pair lookup shared by <see cref="ReplacementSkill"/> and <see cref="ReplacementModules"/>.</summary>
        private static (uint Skill, uint[] Modules) Lookup(ITableService tables, uint skill, IReadOnlySet<uint> groups)
        {
            uint group = skill / 100;

            // No installed key owns this skill's line, so the doll keeps the skill the table gave her.
            if (!groups.Contains(group)) return (0, []);

            (uint Skill, uint[] Modules)? fallback = null;

            foreach (ReplaceSkillData row in tables.GetTable<ReplaceSkillData>())
            {
                // Header-shaped rows carry ids 1..5 and cannot be `gunId*100 + line`.
                if (row.Id < 100_000) continue;

                for (int pair = 0; pair < 4; pair++)
                {
                    uint before = pair switch
                    {
                        0 => row.BeforeSkillGroupId1.FirstOrDefault(),
                        1 => row.BeforeSkillGroupId2.FirstOrDefault(),
                        2 => row.BeforeSkillGroupId3.FirstOrDefault(),
                        _ => row.BeforeSkillGroupId4.FirstOrDefault()
                    };

                    if (before != skill) continue;

                    uint[] now = pair switch
                    {
                        0 => [.. row.NowSkillGroupId1],
                        1 => [.. row.NowSkillGroupId2],
                        2 => [.. row.NowSkillGroupId3],
                        _ => [.. row.NowSkillGroupId4]
                    };

                    if (now.Length == 0) continue;

                    (uint Skill, uint[] Modules) pair_ = (now[0], now.Length > 1 ? now[1..] : []);

                    if (row.Id == group) return pair_;

                    fallback ??= pair_;
                }
            }

            return fallback ?? (0, []);
        }

        /// <summary>
        /// The type-15 **module** skills a doll's grade unlocks — the tail of the camp record's skill list.
        /// </summary>
        /// <remarks>
        /// **`GunGradeData` is the table** (P475): one row per doll per grade (`id = gunId*100 + N`), where `f4` lists the
        /// skills that grade reaches and **`f5` lists the modules they carry**. Qiongjiu at **grade 6** is row `102706`,
        /// whose `f5` is `[102705001, 102704011, 102704033]` — three of the four ids retail appends to her skill list. The
        /// fourth, `102705111`, is the module belonging to the Common Rail replacement (see <see cref="ReplacementSkill"/>),
        /// so `GunGradeData.f5` + the replacement's own module list reproduces retail's tail **exactly**.
        /// <para>
        /// **Row N is the doll at grade N-1** (P532): row 1 carries no cost and the four base skills, rows 2…7 each carry
        /// `cost_piece = 30` — six paid steps for six fortification levels. A grade-g doll therefore reads row `g + 1`;
        /// the earlier `grade == 0 ? 1 : grade` read one grade behind, so the module of the skill the fortification just
        /// upgraded was never sent.
        /// </para>
        /// </remarks>
        public static IReadOnlyList<uint> GradeModules(ITableService tables, uint gunId, uint grade)
        {
            uint rowNumber = Math.Clamp(grade, 0, 6) + 1;

            GunGradeData? row = tables.GetTable<GunGradeData>()
                .FirstOrDefault(candidate => candidate.Id == gunId * 100 + rowNumber);

            return row is null ? [] : [.. row.AddAbbr];
        }

        /// <summary>
        /// The doll's five skill ids **at her fortification grade** — the list the battle actually executes.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **`GunGradeData.f4` is the source** (P532). Row `gunId*100 + N` is the doll at grade N-1, and that row's `f4`
        /// names the skill the grade *reaches* — one upgrade per fortification level. Qiongjiu: V0 has
        /// `0401/0501/0701/0801`, V1 reaches `0502`, V2 `0702`, V3 `0802`, V4 `0402`, V5 `0403`, V6 `0803`.
        /// Taking the highest level seen per skill line across rows 1…grade+1 therefore yields her current set, and at V6
        /// that is `10270101, 10270403, 10270502, 10270702, 10270803` — the exact ids retail's captured record carries
        /// once the fixed-key substitution is applied on top (audit P475 §1).
        /// </para>
        /// <para>
        /// **`f11` is not used**, although it looks like the answer: it is a display CSV of four actives that omits the
        /// 08xx line (retail sends it) and, on doll 1045, holds a module id in a skill's place. `f4` is complete, per
        /// grade, and already in the doll's own order — which is why five dolls (1015, 1021, 1028, 1035, 1058) are
        /// ordered differently from the hardcoded `{101,401,501,701,801}` this replaced.
        /// </para>
        /// <para>
        /// The line-1 skill (`…0101`) is never upgraded and never appears in `f4`; it is the doll's own id. The other four
        /// come from the row rather than being rebuilt from the doll id, because doll 1035's set belongs to 1005
        /// (`10050401…`), and rebuilding it would send five ids that exist in no table — which is what the hardcoded
        /// suffixes did for her.
        /// </para>
        /// </remarks>
        public static IReadOnlyList<uint> GradeSkills(ITableService tables, uint gunId, uint grade)
        {
            uint effectiveGrade = (uint)Math.Clamp(grade, 0, 6);
            uint firstRow = gunId * 100 + 1;
            uint lastRow = gunId * 100 + effectiveGrade + 1;

            List<uint> order = [];
            Dictionary<uint, uint> byLine = [];

            foreach (GunGradeData row in tables.GetTable<GunGradeData>().OrderBy(candidate => candidate.Id))
            {
                if (row.Id < firstRow || row.Id > lastRow) continue;

                foreach (uint skill in row.Abbr)
                {
                    // Skills are `gunId*10000 + a four-digit line/level code`; the tail of the list also carries modules
                    // (nine or ten digits) and those must never be mistaken for a line.
                    if (skill / 10000 is < 1000 or > 9999) continue;

                    uint line = (skill % 10000) / 100;

                    if (!byLine.ContainsKey(line)) order.Add(line);
                    byLine[line] = skill;   // a later row is a higher level of the same line
                }
            }

            if (order.Count == 0) return [];

            return [gunId * 10000 + 101, .. order.Select(line => byLine[line])];
        }

        /// <summary>
        /// The modules that ride with a replacement skill — everything in `ReplaceSkillData`'s `now` list after the skill
        /// itself. Empty when the skill has no replacement.
        /// </summary>
        public static IReadOnlyList<uint> ReplacementModules(ITableService tables, uint skill, IReadOnlySet<uint> groups) =>
            Lookup(tables, skill, groups).Modules;

        /// <summary>Base-128 varint — the encoding every packed field in the camp record uses.</summary>
        private static byte[] Varint(ulong value)
        {
            List<byte> bytes = [];

            do
            {
                byte b = (byte)(value & 0x7F);
                value >>= 7;
                if (value != 0) b |= 0x80;
                bytes.Add(b);
            } while (value != 0);

            return [.. bytes];
        }
    }
}
