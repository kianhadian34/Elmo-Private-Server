using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddGunRemoulding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "RemouldCoreLevel",
                table: "Guns",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "RemouldIdx",
                table: "Guns",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<decimal[]>(
                name: "RemouldPluginUids",
                table: "Guns",
                type: "numeric(20,0)[]",
                nullable: false,
                defaultValue: new[] { 0m, 0m, 0m, 0m, 0m, 0m });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RemouldCoreLevel",
                table: "Guns");

            migrationBuilder.DropColumn(
                name: "RemouldIdx",
                table: "Guns");

            migrationBuilder.DropColumn(
                name: "RemouldPluginUids",
                table: "Guns");
        }
    }
}
