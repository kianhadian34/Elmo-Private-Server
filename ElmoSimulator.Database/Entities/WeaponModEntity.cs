using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace ElmoSimulator.Database.Entities
{
    [Table("WeaponMods")]
    public class WeaponModEntity
    {
        [Key]
        public uint Id { get; set; }

        public uint WeaponModId { get; set; }

        public ulong Uid { get; set; }

        public uint Level { get; set; }

        public uint Field5 { get; set; }

        public uint Field6 { get; set; }

        public ulong Field7 { get; set; }

        /// <summary>
        /// The calibration vector this attachment carried **before** its last calibration, so the client's
        /// "Restore" button (`CS_WeaponModPolarityRollBack`, 11077) can put it back (P367). Zero when no
        /// calibration is pending a decision.
        /// </summary>
        public ulong PreviousSuit { get; set; }

        [JsonIgnore]
        public virtual AccountEntity Account { get; set; } = null!;
    }
}
