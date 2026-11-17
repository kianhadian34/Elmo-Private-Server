using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddGachaUpDollId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "UpDollId",
                table: "GachaProgress",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UpDollId",
                table: "GachaProgress");
        }
    }
}
