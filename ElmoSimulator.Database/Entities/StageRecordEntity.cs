using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ElmoSimulator.Database.Entities
{
    /// <summary>
    /// One row per stage an account has cleared, which is what `SC_StageRecord` should answer from.
    /// </summary>
    /// <remarks>
    /// Before this table the stage-record handler emitted hardcoded constants per requested `type`
    /// (`StageHandler.HandleStageRecord`), so every client view that reads stage records showed another
    /// account's numbers: measured in P286 against retail, `type 14` gets 22 B (one `record`) where we
    /// sent 7,296 B (a whole `records` map). `CS_StageRecord` is keyed by `type`, not by stage id, and
    /// the reply has both a singular `record` and a `records` map, so the type -> stage mapping has to be
    /// resolved from the stage tables rather than assumed.
    /// </remarks>
    [Table("StageRecords")]
    public class StageRecordEntity
    {
        [Key]
        public long Id { get; set; }

        /// <summary>Stage id exactly as the client reports it (e.g. 10104).</summary>
        public uint StageId { get; set; }

        /// <summary>StageRecord.first_pass_time — unix seconds when the account first cleared it.</summary>
        public long FirstPassTime { get; set; }

        /// <summary>StageRecord.complete_challenges.</summary>
        public uint CompleteChallenges { get; set; }

        /// <summary>StageRecord.NOAHEPNBHPG.</summary>
        public bool NOAHEPNBHPG { get; set; }

        /// <summary>StageRecord.HKEGGELDDEP.</summary>
        public long HKEGGELDDEP { get; set; }

        /// <summary>StageRecord.MCDNPPCAFOK.</summary>
        public bool MCDNPPCAFOK { get; set; }

        /// <summary>StageRecord.BEGDAIAHIBG.</summary>
        public uint BEGDAIAHIBG { get; set; }

        /// <summary>StageRecord.CKEMELBKBNE.</summary>
        public bool CKEMELBKBNE { get; set; }

        /// <summary>Owning account (bigint, matching every other account-scoped table).</summary>
        public long AccountUid { get; set; }
    }
}
