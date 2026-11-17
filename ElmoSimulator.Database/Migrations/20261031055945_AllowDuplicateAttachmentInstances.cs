using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElmoSimulator.Database.Migrations
{
    /// <inheritdoc />
    public partial class AllowDuplicateAttachmentInstances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WeaponMods_AccountUid_WeaponModId",
                table: "WeaponMods");

            migrationBuilder.DropIndex(
                name: "IX_WeaponMods_Uid",
                table: "WeaponMods");

            migrationBuilder.CreateIndex(
                name: "IX_WeaponMods_AccountUid_WeaponModId",
                table: "WeaponMods",
                columns: new[] { "AccountUid", "WeaponModId" });

            migrationBuilder.CreateIndex(
                name: "IX_WeaponMods_Uid",
                table: "WeaponMods",
                column: "Uid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WeaponMods_AccountUid_WeaponModId",
                table: "WeaponMods");

            migrationBuilder.DropIndex(
                name: "IX_WeaponMods_Uid",
                table: "WeaponMods");

            migrationBuilder.CreateIndex(
                name: "IX_WeaponMods_AccountUid_WeaponModId",
                table: "WeaponMods",
                columns: new[] { "AccountUid", "WeaponModId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WeaponMods_Uid",
                table: "WeaponMods",
                column: "Uid",
                unique: true);
        }
    }
}
