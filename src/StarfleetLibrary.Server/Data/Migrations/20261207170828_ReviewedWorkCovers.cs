using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReviewedWorkCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkCoverChoices",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreferenceVersion = table.Column<long>(type: "bigint", nullable: false),
                    PreviousAssetId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CoverEditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoverWorkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoverVersion = table.Column<long>(type: "bigint", nullable: false),
                    CoverMetadata = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AssetId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkCoverChoices", x => x.ProposalId);
                    table.ForeignKey(
                        name: "FK_WorkCoverChoices_Definitions_CoverEditionId",
                        column: x => x.CoverEditionId,
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkCoverChoices_Proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "Proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkCoverPreferences",
                columns: table => new
                {
                    WorkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkCoverPreferences", x => x.WorkId);
                    table.ForeignKey(
                        name: "FK_WorkCoverPreferences_Definitions_EditionId",
                        column: x => x.EditionId,
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkCoverPreferences_Works_WorkId",
                        column: x => x.WorkId,
                        principalTable: "Works",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkCoverChoices_CoverEditionId",
                table: "WorkCoverChoices",
                column: "CoverEditionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkCoverPreferences_EditionId",
                table: "WorkCoverPreferences",
                column: "EditionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkCoverChoices");

            migrationBuilder.DropTable(
                name: "WorkCoverPreferences");
        }
    }
}
