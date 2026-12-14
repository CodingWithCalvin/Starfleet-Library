using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarfleetLibrary.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class CompleteSeriesGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CompleteSeries",
                table: "MemberProfiles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValueSql: "'[]'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompleteSeries",
                table: "MemberProfiles");
        }
    }
}
