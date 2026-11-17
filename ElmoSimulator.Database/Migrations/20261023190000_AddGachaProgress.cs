using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ElmoSimulator.Database.Core;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <summary>
    /// Adds the per-account gacha track position.
    /// </summary>
    /// <remarks>
    /// Hand-written because the EF tooling is not installed on this machine (`dotnet ef` is
    /// unavailable), so the model snapshot is NOT updated by this file. If the tooling is installed
    /// later, run `dotnet ef migrations add` and expect it to want a no-op or a rename for this
    /// table; reconcile it rather than generating a second create.
    /// </remarks>
    [DbContext(typeof(ElmoSimulatorDbContext))]
    [Migration("20261023190000_AddGachaProgress")]
    public partial class AddGachaProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GachaProgress",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    GachaId = table.Column<long>(type: "bigint", nullable: false),
                    Step = table.Column<int>(type: "integer", nullable: false),
                    AccountUid = table.Column<long>(type: "bigint", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GachaProgress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GachaProgress_Accounts_AccountUid",
                        column: x => x.AccountUid,
                        principalTable: "Accounts",
                        principalColumn: "Uid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GachaProgress_AccountUid_GachaId",
                table: "GachaProgress",
                columns: new[] { "AccountUid", "GachaId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "GachaProgress");
        }
    }
}
