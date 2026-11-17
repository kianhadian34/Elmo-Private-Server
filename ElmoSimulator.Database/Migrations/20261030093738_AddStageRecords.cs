using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <summary>
    /// Stage progress per account, so `SC_StageRecord` can answer from data instead of constants.
    /// </summary>
    /// <remarks>
    /// Scaffolded with `dotnet ef migrations add AddStageRecords -p ElmoSimulator.Database
    /// -s ElmoSimulator.Database`. EF also emitted `CreateTable("GachaProgress")` plus its index, and the
    /// matching drops in `Down`, although every database already has that table and
    /// `__EFMigrationsHistory` lists `20261023190000_AddGachaProgress`; applying those throws
    /// `42P07 relation "GachaProgress" already exists`. Those statements were removed by hand (P292).
    /// **Re-check this file after the next scaffold.**
    /// </remarks>
    public partial class AddStageRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StageRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StageId = table.Column<long>(type: "bigint", nullable: false),
                    AccountUid = table.Column<long>(type: "bigint", nullable: false),
                    FirstPassTime = table.Column<long>(type: "bigint", nullable: false),
                    CompleteChallenges = table.Column<long>(type: "bigint", nullable: false),
                    NOAHEPNBHPG = table.Column<bool>(type: "boolean", nullable: false),
                    HKEGGELDDEP = table.Column<long>(type: "bigint", nullable: false),
                    MCDNPPCAFOK = table.Column<bool>(type: "boolean", nullable: false),
                    BEGDAIAHIBG = table.Column<long>(type: "bigint", nullable: false),
                    CKEMELBKBNE = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StageRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StageRecords_AccountUid_StageId",
                table: "StageRecords",
                columns: new[] { "AccountUid", "StageId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StageRecords");
        }
    }
}
