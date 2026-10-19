using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class DaysAsUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DayCapacity",
                table: "Sections",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<int>(
                name: "Day",
                table: "Items",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // 예전에는 Section 전체 순서(Position)를 ItemsPerDay개씩 묶어 Day를 계산했다. 그 결과를 Day와 Day 안 순서로 저장한다.
            // 두 SET 식은 모두 바꾸기 전의 Position을 읽는다.
            migrationBuilder.Sql("""
                UPDATE "Items" SET
                    "Day" = ("Position" - 1) / (SELECT s."ItemsPerDay" FROM "Sections" s WHERE s."Id" = "Items"."SectionId") + 1,
                    "Position" = ("Position" - 1) % (SELECT s."ItemsPerDay" FROM "Sections" s WHERE s."Id" = "Items"."SectionId") + 1;
                """);
            // 예전 최대 Item 수를 Day 수로 바꾼다. 기본값 100보다 작게 만들지는 않는다.
            migrationBuilder.Sql("""
                UPDATE "Sections" SET "DayCapacity" = GREATEST(100, ("Capacity" + "ItemsPerDay" - 1) / "ItemsPerDay");
                """);

            migrationBuilder.DropIndex(
                name: "IX_Items_SectionId_Position",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Capacity",
                table: "Sections");

            migrationBuilder.DropColumn(
                name: "ItemsPerDay",
                table: "Sections");

            migrationBuilder.CreateIndex(
                name: "IX_Items_SectionId_Day_Position",
                table: "Items",
                columns: new[] { "SectionId", "Day", "Position" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Capacity",
                table: "Sections",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<int>(
                name: "ItemsPerDay",
                table: "Sections",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // 예전 형식으로 되돌린다: Section 전체 순서, 하루 1개. Day마다 Item 수가 달랐다면 일정은 그대로 돌아오지 않는다.
            migrationBuilder.Sql("""
                UPDATE "Items" SET "Position" = r.rn
                FROM (SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "SectionId" ORDER BY "Day", "Position", "Id") AS rn FROM "Items") AS r
                WHERE r."Id" = "Items"."Id";
                """);
            migrationBuilder.Sql("""
                UPDATE "Sections" SET "Capacity" = GREATEST(100, (SELECT COUNT(*) FROM "Items" i WHERE i."SectionId" = "Sections"."Id"));
                """);

            migrationBuilder.DropIndex(
                name: "IX_Items_SectionId_Day_Position",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Day",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "DayCapacity",
                table: "Sections");

            migrationBuilder.CreateIndex(
                name: "IX_Items_SectionId_Position",
                table: "Items",
                columns: new[] { "SectionId", "Position" });
        }
    }
}
