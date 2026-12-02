using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class MemberDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsHistoricalContributor",
                table: "Members",
                type: "bit",
                nullable: false,
                defaultValue: false);
            SetImportDeletion(migrationBuilder, ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            SetImportDeletion(migrationBuilder, ReferentialAction.Restrict);
            migrationBuilder.DropColumn(
                name: "IsHistoricalContributor",
                table: "Members");
        }

        // Archived import payloads and their selections belong exclusively to the account.
        private static void SetImportDeletion(MigrationBuilder migrationBuilder, ReferentialAction onDelete)
        {
            migrationBuilder.DropForeignKey(name: "FK_ImportSelections_Imports_ImportId", table: "ImportSelections");
            migrationBuilder.DropForeignKey(name: "FK_Imports_Members_MemberId", table: "Imports");
            migrationBuilder.AddForeignKey(name: "FK_Imports_Members_MemberId", table: "Imports", column: "MemberId",
                principalTable: "Members", principalColumn: "Id", onDelete: onDelete);
            migrationBuilder.AddForeignKey(name: "FK_ImportSelections_Imports_ImportId", table: "ImportSelections", column: "ImportId",
                principalTable: "Imports", principalColumn: "Id", onDelete: onDelete);
        }
    }
}
