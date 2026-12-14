using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class BuyingGuideIncludeComics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IncludeComics",
                table: "MemberProfiles",
                type: "bit",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IncludeComics",
                table: "MemberProfiles");
        }
    }
}
