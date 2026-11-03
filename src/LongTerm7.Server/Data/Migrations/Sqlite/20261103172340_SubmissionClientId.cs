using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class SubmissionClientId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Submissions_UserId",
                table: "Submissions");

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                table: "Submissions",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // 있던 제출마다 id를 새로 붙인다. EF는 SQLite에 Guid를 대문자 "D" 형식 문자열로 둔다.
            migrationBuilder.Sql("""
                UPDATE "Submissions" SET "ClientId" = hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6));
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_UserId_ClientId",
                table: "Submissions",
                columns: new[] { "UserId", "ClientId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Submissions_UserId_ClientId",
                table: "Submissions");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Submissions");

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_UserId",
                table: "Submissions",
                column: "UserId");
        }
    }
}
