using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ElmoSimulator.Database.Core;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <summary>
    /// Adds the per-banner access counter the every-10th guarantee is keyed to.
    /// </summary>
    /// <remarks>
    /// Hand-written, like <c>AddGachaProgress</c>: `dotnet ef` is not installed on this machine, so
    /// the model snapshot is not updated by this file. Reconcile rather than regenerate if the
    /// tooling is installed later.
    ///
    /// Existing rows default to 0, which makes the next access on an old banner count as the first
    /// in its rotation. That is harmless: it can only delay one guarantee by at most nine pulls,
    /// never grant one early.
    /// </remarks>
    [DbContext(typeof(ElmoSimulatorDbContext))]
    [Migration("20261024120000_AddGachaPulls")]
    public partial class AddGachaPulls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Pulls",
                table: "GachaProgress",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Pulls", table: "GachaProgress");
        }
    }
}
