using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LongTerm7.Server.Data.Migrations.Sqlite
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
            // SQLite는 표 이름을 바꾸면 다른 표의 외래 키가 가리키는 이름도 함께 바꾼다. 인덱스는 이름을 바꿀 수 없어서 다시 만든다.
            migrationBuilder.DropIndex(name: "IX_Sections_UserId_Name", table: "Sections");
            migrationBuilder.DropIndex(name: "IX_Items_SectionId_Day_Position", table: "Items");
            migrationBuilder.DropIndex(name: "IX_Submissions_ItemId_Id", table: "Submissions");
            migrationBuilder.DropIndex(name: "IX_Submissions_SectionId_StudyDate", table: "Submissions");
            migrationBuilder.RenameTable(name: "Sections", newName: "Courses");
            migrationBuilder.RenameTable(name: "Items", newName: "Cards");
            migrationBuilder.RenameColumn(name: "SectionId", table: "Cards", newName: "CourseId");
            migrationBuilder.RenameColumn(name: "AnchorDay", table: "Courses", newName: "AnchorProgress");
            migrationBuilder.RenameColumn(name: "ItemId", table: "Submissions", newName: "CardId");
            migrationBuilder.RenameColumn(name: "SectionId", table: "Submissions", newName: "CourseId");
            migrationBuilder.CreateIndex(name: "IX_Courses_UserId_Name", table: "Courses", columns: new[] { "UserId", "Name" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_Cards_CourseId_Day_Position", table: "Cards", columns: new[] { "CourseId", "Day", "Position" });
            migrationBuilder.CreateIndex(name: "IX_Submissions_CardId_Id", table: "Submissions", columns: new[] { "CardId", "Id" });
            migrationBuilder.CreateIndex(name: "IX_Submissions_CourseId_StudyDate", table: "Submissions", columns: new[] { "CourseId", "StudyDate" });

            migrationBuilder.AddColumn<int>(
                name: "Direction",
                table: "Courses",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Direction", table: "Courses");

            migrationBuilder.DropIndex(name: "IX_Courses_UserId_Name", table: "Courses");
            migrationBuilder.DropIndex(name: "IX_Cards_CourseId_Day_Position", table: "Cards");
            migrationBuilder.DropIndex(name: "IX_Submissions_CardId_Id", table: "Submissions");
            migrationBuilder.DropIndex(name: "IX_Submissions_CourseId_StudyDate", table: "Submissions");
            migrationBuilder.RenameColumn(name: "CourseId", table: "Submissions", newName: "SectionId");
            migrationBuilder.RenameColumn(name: "CardId", table: "Submissions", newName: "ItemId");
            migrationBuilder.RenameColumn(name: "AnchorProgress", table: "Courses", newName: "AnchorDay");
            migrationBuilder.RenameColumn(name: "CourseId", table: "Cards", newName: "SectionId");
            migrationBuilder.RenameTable(name: "Cards", newName: "Items");
            migrationBuilder.RenameTable(name: "Courses", newName: "Sections");
            migrationBuilder.CreateIndex(name: "IX_Sections_UserId_Name", table: "Sections", columns: new[] { "UserId", "Name" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_Items_SectionId_Day_Position", table: "Items", columns: new[] { "SectionId", "Day", "Position" });
            migrationBuilder.CreateIndex(name: "IX_Submissions_ItemId_Id", table: "Submissions", columns: new[] { "ItemId", "Id" });
            migrationBuilder.CreateIndex(name: "IX_Submissions_SectionId_StudyDate", table: "Submissions", columns: new[] { "SectionId", "StudyDate" });
        }
    }
}
