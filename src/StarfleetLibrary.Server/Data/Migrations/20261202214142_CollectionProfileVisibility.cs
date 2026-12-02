using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class CollectionProfileVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ShareAvatar",
                table: "MemberProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShareBio",
                table: "MemberProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShareFavoriteSeries",
                table: "MemberProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShareLocation",
                table: "MemberProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShareAvatar",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "ShareBio",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "ShareFavoriteSeries",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "ShareLocation",
                table: "MemberProfiles");
        }
    }
}
