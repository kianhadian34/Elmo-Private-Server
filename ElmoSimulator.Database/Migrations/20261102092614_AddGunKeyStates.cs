using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddGunKeyStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KeyStates",
                table: "Guns",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeyStates",
                table: "Guns");
        }
    }
}
