using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace ElmoSimulator.Database.Entities
{
    [Table("Guns")]
    public class GunEntity
    {
        [Key]
        public uint Id { get; set; }

        public uint GunId { get; set; }

        public int Level { get; set; } = 1;

        public uint Exp { get; set; } = 120;

        public uint Energy { get; set; } = 120;

        public uint GunClass { get; set; } = 1;

        public uint CostumeId { get; set; }

        public uint CostumeParts { get; set; }

        public uint Grade { get; set; }

        public uint AuthLevel { get; set; }

        public uint WeaponId { get; set; }

        public bool IsGetPublicTalentSkillItem { get; set; }

        public bool IsAllTalentUnlock { get; set; }

        /// <summary>
        /// Whether the doll's Peak (Expansion) Key is installed in the Key Regulation ring. The key itself is
        /// carried in <c>Gun.NJKHKDCNJPK</c> (field 52) only while this is true, so the player can uninstall it
        /// without losing the Helix node that grants it.
        /// </summary>
        public bool IsPeakTalentKeyInstalled { get; set; }

        public uint Preset { get; set; }

        public uint PresetId { get; set; }

        public uint TalentResetNum { get; set; }

        public uint[] PrivateTalentSkillItems { get; set; } = [0, 0, 0];

        public uint[] PublicTalentSkillItems { get; set; } = [0, 0, 0];

        public ulong[] PublicTalentSkillItemsUid { get; set; } = [0, 0, 0];

        public Dictionary<ulong, uint> TalentTree { get; set; } = [];

        public Dictionary<uint, uint> GunTalentConsume { get; set; } = [];

        public uint LoveLevel { get; set; } = 1;

        public long LoveExp { get; set; }

        /// <summary>
        /// The Affinity Key installed in the doll's affinity ring (`TalentKeyData` type 4), 0 when the ring is empty.
        /// </summary>
        /// <remarks>
        /// The affinity ring is its own slot: `CS_GunLoveTalentSkillItemBelong` (11193) installs into it and its reply
        /// carries `GunAndSkills` + a `PublicSkillItem`, i.e. the same shape as the Common ring but a different message.
        /// It cannot share `PublicTalentSkillItems` — that array is the Common ring the client renders separately, and
        /// mixing the two put an affinity key in a Common slot.
        /// </remarks>
        public uint LoveTalentSkillItem { get; set; }

        /// <summary>Instance id of the installed Affinity Key, echoed back so the key list can mark it bound.</summary>
        public ulong LoveTalentSkillItemUid { get; set; }

        /// <summary>
        /// Covenant ("vow") formed with this doll — `Gun.love.f4` (`APPPIAJDHLD`). Paints the ring on her hand and
        /// carries the 5 % endowment the Covenant panel draws.
        /// </summary>
        public bool IsCovenanted { get; set; }

        /// <summary>When the Covenant was formed — `Gun.love.f5` (`PCPEAMOJPCF`), and what `SC_LoveVow` echoes.</summary>
        public long CovenantTime { get; set; }

        /// <summary>
        /// Remoulding Pattern level — `grass_group.idx` (0…60), raised with Growth Data (`ItemData` type 99).
        /// </summary>
        /// <remarks>
        /// The client gates the whole Remoulding Pattern slot on this field's presence: with no `grass_group` at all it
        /// prints "Unlocks after reaching Level 55" on a level-60 doll, which is what P376 chased for a session. The
        /// pattern level is NOT the doll's combat level.
        /// </remarks>
        public uint RemouldIdx { get; set; }

        /// <summary>Remoulding core level — `grass_group.core_level` (retail's maxed doll carries 19).</summary>
        public uint RemouldCoreLevel { get; set; }

        /// <summary>
        /// Instance uids of the six installed Growth Data plugins — `grass_group.plugin_uids`.
        /// </summary>
        /// <remarks>Slot index is positional: one uid per slot, 0 = empty. Stored as a Postgres `numeric(20,0)[]`.</remarks>
        public ulong[] RemouldPluginUids { get; set; } = [0, 0, 0, 0, 0, 0];

        /// <summary>
        /// Universal-key evolution state, keyed by key instance id — the key's `locked` word.
        /// </summary>
        /// <remarks>
        /// **The word is OPAQUE and deliberately not decoded.** `CS_PublicTalentItemLevelUp` (11191) carries it in its
        /// `locked` field for all three actions (level up, choose array, reset), and the same field is published per key
        /// in `SC_PublicTalentSkillItems` (`PublicSkillItem.locked`, which this server used to send as 0 for every key —
        /// that is why the evolve page showed "Unknown" for both array rows). The client computes the word; the server
        /// stores and echoes it. Measured: two different array picks sent the *identical* word while the server never
        /// answered, and the level-up request carried no `level` field at all.
        /// </remarks>
        public Dictionary<ulong, ulong> KeyStates { get; set; } = [];

        public DateTime TimeCreated { get; set; }

        [JsonIgnore]
        public virtual AccountEntity Account { get; set; } = null!;
    }
}
