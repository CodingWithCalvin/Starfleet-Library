using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReviewedEditionWorkLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EditionWorkLinks",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceWorkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetEditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetWorkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetVersion = table.Column<long>(type: "bigint", nullable: false),
                    TargetMetadata = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditionWorkLinks", x => x.ProposalId);
                    table.ForeignKey(
                        name: "FK_EditionWorkLinks_Definitions_TargetEditionId",
                        column: x => x.TargetEditionId,
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EditionWorkLinks_Proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "Proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EditionWorkLinks_TargetEditionId",
                table: "EditionWorkLinks",
                column: "TargetEditionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EditionWorkLinks");
        }
    }
}
