using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class MemberCollectionSharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Friendships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FirstMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SecondMemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FirstRequested = table.Column<bool>(type: "bit", nullable: false),
                    Accepted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Friendships", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Friendships_Members_FirstMemberId",
                        column: x => x.FirstMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Friendships_Members_SecondMemberId",
                        column: x => x.SecondMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SharingProfiles",
                columns: table => new
                {
                    MemberId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FriendCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PublicToken = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SharingProfiles", x => x.MemberId);
                    table.ForeignKey(
                        name: "FK_SharingProfiles_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Friendships_FirstMemberId_SecondMemberId",
                table: "Friendships",
                columns: new[] { "FirstMemberId", "SecondMemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Friendships_SecondMemberId",
                table: "Friendships",
                column: "SecondMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_SharingProfiles_FriendCode",
                table: "SharingProfiles",
                column: "FriendCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SharingProfiles_PublicToken",
                table: "SharingProfiles",
                column: "PublicToken",
                unique: true,
                filter: "[PublicToken] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Friendships");

            migrationBuilder.DropTable(
                name: "SharingProfiles");
        }
    }
}
