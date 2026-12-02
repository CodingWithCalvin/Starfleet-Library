using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class PublicCollectionHandles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PublicHandle",
                table: "SharingProfiles",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SharingProfiles_PublicHandle",
                table: "SharingProfiles",
                column: "PublicHandle",
                unique: true,
                filter: "[PublicHandle] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SharingProfiles_PublicHandle",
                table: "SharingProfiles");

            migrationBuilder.DropColumn(
                name: "PublicHandle",
                table: "SharingProfiles");
        }
    }
}
