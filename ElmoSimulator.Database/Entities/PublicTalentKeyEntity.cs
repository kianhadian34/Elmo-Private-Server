using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace ElmoSimulator.Database.Entities
{
    /// <summary>
    /// A Universal Key's evolution, stored against the <b>account</b> — not against a doll.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The key is an inventory item: it has one instance id, the player owns one copy, and it can be installed in any
    /// doll's ring. Its evolution therefore belongs to the key, and only to the key.
    /// </para>
    /// <para>
    /// It used to live in <see cref="GunEntity.KeyStates"/> — a per-doll dictionary keyed by an instance id that embeds
    /// the doll that minted it. Everything that went wrong followed from that: moving a key minted a new id and the
    /// word read back as zero, and once the doll-scoped id stopped matching, copies of the same key diverged across
    /// dolls. <c>StateId</c>, <c>StateAcross</c>, <c>TransferState</c> and <c>ResolveHolder</c> were all compensations
    /// for the state being in the wrong place; this table removes the need for them.
    /// </para>
    /// </remarks>
    [Table("PublicTalentKeys")]
    public class PublicTalentKeyEntity
    {
        [Key]
        public uint Id { get; set; }

        /// <summary>The key's id — `901017` for a Common Key, `911017` for an Affinity Key.</summary>
        public uint KeyId { get; set; }

        /// <summary>The opaque evolution word exactly as the client sent it: three 16-bit `attr &lt;&lt; 8 | level` rows.</summary>
        public ulong State { get; set; }

        [JsonIgnore]
        public virtual AccountEntity Account { get; set; } = null!;
    }
}
