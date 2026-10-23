using System.ComponentModel.DataAnnotations;

namespace NTRSimulator.Database.Entities
{
    /// <summary>
    /// How far an account has advanced along a gacha banner's reward track.
    /// </summary>
    /// <remarks>
    /// A banner is not a probability table: the standalone client's table data describes a fixed
    /// track of rewards (config 101 has five groups of ten = 50 steps, matching the banner's
    /// "guaranteed Elite Doll within 50 accesses"). The step has to survive a relogin, otherwise the
    /// guarantee can never fire and the pity counter shown to the player drifts from the server.
    /// </remarks>
    public class GachaProgressEntity
    {
        [Key]
        public uint Id { get; set; }

        /// <summary>Banner id exactly as the client requests it (e.g. 4101).</summary>
        public uint GachaId { get; set; }

        /// <summary>Zero-based position on the reward track.</summary>
        public int Step { get; set; }

        public virtual AccountEntity Account { get; set; } = null!;
    }
}
