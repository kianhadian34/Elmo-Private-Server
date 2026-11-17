using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ElmoSimulator.Database.Core;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <summary>
    /// Tracks whether a doll's Peak (Expansion) Key is installed in the Key Regulation ring.
    /// </summary>
    /// <remarks>
    /// The key used to be derived from the Helix node alone, which meant the player could never uninstall it: the
    /// ring showed it again on every login. The key's presence in <c>Gun</c> field 52 now follows this flag, so the
    /// node can stay active while the key is out of the ring.
    /// </remarks>
    [DbContext(typeof(ElmoSimulatorDbContext))]
    [Migration("20261029200000_AddPeakTalentKeyInstalled")]
    public partial class AddPeakTalentKeyInstalled : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPeakTalentKeyInstalled",
                table: "Guns",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPeakTalentKeyInstalled",
                table: "Guns");
        }
    }
}
