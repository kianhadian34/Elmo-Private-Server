using System.ComponentModel.DataAnnotations;

namespace ElmoSimulator.Database.Entities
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

        /// <summary>
        /// Total accesses on this banner. The "every 10th access guarantees a Standard Doll, Standard
        /// Weapon or Elite Doll" rule is keyed to this, not to <see cref="Step"/>.
        /// </summary>
        /// <remarks>
        /// <see cref="Step"/> is the Elite-free streak and resets whenever an Elite drops, so a
        /// guarantee keyed to it is skipped by any ten-pull that contains an Elite — observed live:
        /// nine retired weapons plus one Elite, no Standard at all.
        /// </remarks>
        public int Pulls { get; set; }

        /// <summary>
        /// True when the player lost the banner's 50/50 and the next Elite is therefore guaranteed to be
        /// the featured doll. Cleared when that guaranteed Elite is handed out.
        /// </summary>
        /// <remarks>
        /// Observed live before this existed: the player lost the Phaetusa banner's 50/50 to Sabrina, and
        /// the next Elite was Mosin-Nagant instead of the guaranteed Phaetusa — the flag was always false
        /// because nothing ever set it.
        /// </remarks>
        public bool SsrUp { get; set; }

        /// <summary>
        /// The doll the player picked as this banner's "up" target, from `CS_GachaSelectUp` (P303). `0` = none.
        /// </summary>
        /// <remarks>
        /// Persisted per (account, banner) on the same row that holds the pull counters, so a selection survives a
        /// relog. Deliberately not validated against the banner's featured list yet: `GachaData.f30` carries the
        /// featured doll, but the client offers choices we have not decoded, and rejecting a legitimate pick is
        /// worse than storing one we cannot verify.
        /// </remarks>
        public uint UpDollId { get; set; }

        public virtual AccountEntity Account { get; set; } = null!;
    }
}
