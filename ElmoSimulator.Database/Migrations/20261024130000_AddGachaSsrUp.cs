using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ElmoSimulator.Database.Core;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <summary>
    /// Adds the lost-50/50 flag: once set, the banner's next Elite is the featured doll.
    /// </summary>
    /// <remarks>
    /// Hand-written, like <c>AddGachaProgress</c> and <c>AddGachaPulls</c>: `dotnet ef` is not installed
    /// on this machine, so the model snapshot is not updated here. Reconcile rather than regenerate if the
    /// tooling is installed later.
    ///
    /// Existing rows default to false, which is the safe direction: it can only cost one extra 50/50,
    /// never grant the featured doll early.
    /// </remarks>
    [DbContext(typeof(ElmoSimulatorDbContext))]
    [Migration("20261024130000_AddGachaSsrUp")]
    public partial class AddGachaSsrUp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SsrUp",
                table: "GachaProgress",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SsrUp", table: "GachaProgress");
        }
    }
}
