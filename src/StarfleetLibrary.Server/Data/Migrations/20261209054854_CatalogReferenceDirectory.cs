using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class CatalogReferenceDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Series",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    TitlePrefixes = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Series", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoryArcs",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ReadingList = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoryArcs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ArcSeries",
                columns: table => new
                {
                    ArcId = table.Column<string>(type: "nvarchar(100)", nullable: false),
                    SeriesId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArcSeries", x => new { x.ArcId, x.SeriesId });
                    table.ForeignKey(
                        name: "FK_ArcSeries_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ArcSeries_StoryArcs_ArcId",
                        column: x => x.ArcId,
                        principalTable: "StoryArcs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArcSeries_SeriesId",
                table: "ArcSeries",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_Series_Code",
                table: "Series",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Series_NameKey",
                table: "Series",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoryArcs_NameKey",
                table: "StoryArcs",
                column: "NameKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArcSeries");

            migrationBuilder.DropTable(
                name: "Series");

            migrationBuilder.DropTable(
                name: "StoryArcs");
        }
    }
}
