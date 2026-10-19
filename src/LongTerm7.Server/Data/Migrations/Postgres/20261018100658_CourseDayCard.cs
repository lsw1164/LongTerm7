using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Postgres
{
    /// <summary>
    /// Section → Course, Item → Card, AnchorDay → AnchorProgress (docs/design.md §1). 데이터와 제출 기록을 그대로 두려고 표와 열의 이름만 바꾼다.
    /// 그리고 코스마다 출제 방향(Direction, 0 = 한→영)을 둔다.
    /// </summary>
    public partial class CourseDayCard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "Sections", newName: "Courses");
            migrationBuilder.RenameTable(name: "Items", newName: "Cards");
            migrationBuilder.RenameColumn(name: "SectionId", table: "Cards", newName: "CourseId");
            migrationBuilder.RenameColumn(name: "AnchorDay", table: "Courses", newName: "AnchorProgress");
            migrationBuilder.RenameColumn(name: "ItemId", table: "Submissions", newName: "CardId");
            migrationBuilder.RenameColumn(name: "SectionId", table: "Submissions", newName: "CourseId");
            migrationBuilder.RenameIndex(name: "IX_Sections_UserId_Name", table: "Courses", newName: "IX_Courses_UserId_Name");
            migrationBuilder.RenameIndex(name: "IX_Items_SectionId_Day_Position", table: "Cards", newName: "IX_Cards_CourseId_Day_Position");
            migrationBuilder.RenameIndex(name: "IX_Submissions_ItemId_Id", table: "Submissions", newName: "IX_Submissions_CardId_Id");
            migrationBuilder.RenameIndex(name: "IX_Submissions_SectionId_StudyDate", table: "Submissions", newName: "IX_Submissions_CourseId_StudyDate");

            // 제약과 시퀀스 이름도 새로 만든 DB와 같게 맞춘다. 다음 마이그레이션이 제약을 이름으로 찾는다.
            migrationBuilder.Sql("""
                ALTER TABLE "Courses" RENAME CONSTRAINT "PK_Sections" TO "PK_Courses";
                ALTER TABLE "Courses" RENAME CONSTRAINT "FK_Sections_Users_UserId" TO "FK_Courses_Users_UserId";
                ALTER TABLE "Cards" RENAME CONSTRAINT "PK_Items" TO "PK_Cards";
                ALTER TABLE "Cards" RENAME CONSTRAINT "FK_Items_Sections_SectionId" TO "FK_Cards_Courses_CourseId";
                ALTER TABLE "Submissions" RENAME CONSTRAINT "FK_Submissions_Items_ItemId" TO "FK_Submissions_Cards_CardId";
                ALTER SEQUENCE "Sections_Id_seq" RENAME TO "Courses_Id_seq";
                ALTER SEQUENCE "Items_Id_seq" RENAME TO "Cards_Id_seq";
                """);

            migrationBuilder.AddColumn<int>(
                name: "Direction",
                table: "Courses",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Direction", table: "Courses");

            migrationBuilder.Sql("""
                ALTER TABLE "Courses" RENAME CONSTRAINT "PK_Courses" TO "PK_Sections";
                ALTER TABLE "Courses" RENAME CONSTRAINT "FK_Courses_Users_UserId" TO "FK_Sections_Users_UserId";
                ALTER TABLE "Cards" RENAME CONSTRAINT "PK_Cards" TO "PK_Items";
                ALTER TABLE "Cards" RENAME CONSTRAINT "FK_Cards_Courses_CourseId" TO "FK_Items_Sections_SectionId";
                ALTER TABLE "Submissions" RENAME CONSTRAINT "FK_Submissions_Cards_CardId" TO "FK_Submissions_Items_ItemId";
                ALTER SEQUENCE "Courses_Id_seq" RENAME TO "Sections_Id_seq";
                ALTER SEQUENCE "Cards_Id_seq" RENAME TO "Items_Id_seq";
                """);

            migrationBuilder.RenameIndex(name: "IX_Courses_UserId_Name", table: "Courses", newName: "IX_Sections_UserId_Name");
            migrationBuilder.RenameIndex(name: "IX_Cards_CourseId_Day_Position", table: "Cards", newName: "IX_Items_SectionId_Day_Position");
            migrationBuilder.RenameIndex(name: "IX_Submissions_CardId_Id", table: "Submissions", newName: "IX_Submissions_ItemId_Id");
            migrationBuilder.RenameIndex(name: "IX_Submissions_CourseId_StudyDate", table: "Submissions", newName: "IX_Submissions_SectionId_StudyDate");
            migrationBuilder.RenameColumn(name: "CourseId", table: "Submissions", newName: "SectionId");
            migrationBuilder.RenameColumn(name: "CardId", table: "Submissions", newName: "ItemId");
            migrationBuilder.RenameColumn(name: "AnchorProgress", table: "Courses", newName: "AnchorDay");
            migrationBuilder.RenameColumn(name: "CourseId", table: "Cards", newName: "SectionId");
            migrationBuilder.RenameTable(name: "Cards", newName: "Items");
            migrationBuilder.RenameTable(name: "Courses", newName: "Sections");
        }
    }
}
