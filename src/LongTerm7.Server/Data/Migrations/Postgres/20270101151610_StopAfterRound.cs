using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Postgres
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
                type: "integer",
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
