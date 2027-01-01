using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class StopAfterRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StopAfterRound",
                table: "Courses",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StopAfterRound",
                table: "Courses");
        }
    }
}
