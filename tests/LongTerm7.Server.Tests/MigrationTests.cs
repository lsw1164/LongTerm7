using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LongTerm7.Server.Tests;

/// <summary>예전 스키마로 넣은 데이터가 마이그레이션 뒤에도 그대로 남는지 확인한다. 예전 표와 열 이름은 raw SQL로만 쓴다.</summary>
public sealed class MigrationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"lt7-migration-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private SqliteAppDbContext Open() =>
        new(new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite($"Data Source={_dbPath}").Options);

    private static string Migration(DbContext db, string suffix) => db.Database.GetMigrations().Single(m => m.EndsWith(suffix));

    [Fact]
    public async Task Days_as_units_keeps_each_card_on_its_old_day()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration(db, "_Initial"));

        // 하루 3개씩, 최대 30개인 Section에 Item 7개: 예전 Day는 1,1,1,2,2,2,3
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Id","Subject","Email","Name","TimeZone","RolloverHour","CreatedAt") VALUES (1,'dev:a','a@test.dev','A','Asia/Seoul',4,'2026-10-01');
            INSERT INTO "Sections" ("Id","UserId","Name","ItemsPerDay","Capacity","IsActive","SortOrder","CreatedAt","UpdatedAt") VALUES (1,1,'old',3,30,0,1,'2026-10-01','2026-10-01');
            INSERT INTO "Sections" ("Id","UserId","Name","ItemsPerDay","Capacity","IsActive","SortOrder","CreatedAt","UpdatedAt") VALUES (2,1,'big',1,500,0,2,'2026-10-01','2026-10-01');
            """);
        for (var p = 1; p <= 7; p++)
        {
            await db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "Items" ("SectionId","Position","Korean","English","CreatedAt","UpdatedAt") VALUES (1,{0},{1},{2},'2026-10-01','2026-10-01')""",
                p, $"한글 {p}", $"English {p}");
        }

        await migrator.MigrateAsync();

        var cards = await db.Cards.Where(c => c.CourseId == 1).OrderBy(c => c.Korean).Select(c => new { c.Day, c.Position }).ToListAsync();
        Assert.Equal([(1, 1), (1, 2), (1, 3), (2, 1), (2, 2), (2, 3), (3, 1)], cards.Select(c => (c.Day, c.Position)));
        var capacities = await db.Courses.OrderBy(c => c.Id).Select(c => c.DayCapacity).ToListAsync();
        Assert.Equal([100, 500], capacities); // ceil(30/3)=10은 기본값 100으로, 500/1은 그대로
    }

    [Fact]
    public async Task Course_day_card_keeps_sections_items_and_submissions()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration(db, "_DaysAsUnits"));
        await SeedDaysAsUnitsAsync(db);

        await migrator.MigrateAsync();

        var course = await db.Courses.Include(c => c.Cards).ThenInclude(c => c.Submissions).SingleAsync();
        Assert.Equal(("기본동사 get", 100, CardDirection.KoreanToEnglish), (course.Name, course.DayCapacity, course.Direction));
        Assert.Equal((true, 96, "2026-10-17"), (course.IsActive, course.AnchorProgress, course.AnchorDate));
        Assert.Equal([(1, 1, "가"), (1, 2, "나"), (2, 1, "다")], course.Cards.OrderBy(c => c.Id).Select(c => (c.Day, c.Position, c.Korean)));
        var submission = Assert.Single(course.Cards.Single(c => c.Korean == "나").Submissions);
        Assert.Equal(("I go.", course.Id), (submission.Text, submission.CourseId));

        // 이름을 바꾼 뒤에도 새 행이 들어가고, 외래 키가 새 표를 가리켜서 코스를 지우면 카드와 제출 기록도 지워진다.
        var added = new Card { CourseId = course.Id, Day = 2, Position = 2, Korean = "라", English = "d" };
        db.Cards.Add(added);
        await db.SaveChangesAsync();
        Assert.True(added.Id > 3);

        await db.Database.ExecuteSqlRawAsync("""DELETE FROM "Courses" """);
        Assert.Equal((0, 0), (await db.Cards.CountAsync(), await db.Submissions.CountAsync()));
    }

    [Fact]
    public async Task Course_day_card_down_restores_old_names()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration(db, "_DaysAsUnits"));
        await SeedDaysAsUnitsAsync(db);
        await migrator.MigrateAsync();

        await migrator.MigrateAsync(Migration(db, "_DaysAsUnits"));
        var counts = await db.Database
            .SqlQueryRaw<int>("""SELECT (SELECT COUNT(*) FROM "Sections") * 100 + (SELECT COUNT(*) FROM "Items") * 10 + (SELECT COUNT(*) FROM "Submissions" WHERE "ItemId" = 2 AND "SectionId" = 1) AS "Value" """)
            .SingleAsync();
        Assert.Equal(131, counts);

        await migrator.MigrateAsync();
        Assert.Equal(3, await db.Cards.CountAsync());
    }

    [Fact]
    public async Task Submission_client_id_gives_each_existing_submission_its_own_id()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration(db, "_CardGrades"));
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Id","Subject","Email","Name","TimeZone","RolloverHour","CreatedAt") VALUES (1,'dev:a','a@test.dev','A','Asia/Seoul',4,'2026-10-01');
            INSERT INTO "Courses" ("Id","UserId","Name","DayCapacity","Direction","IsActive","SortOrder","CreatedAt","UpdatedAt") VALUES (1,1,'c',100,0,0,1,'2026-10-01','2026-10-01');
            INSERT INTO "Cards" ("Id","CourseId","Day","Position","Korean","English","CreatedAt","UpdatedAt") VALUES (1,1,1,1,'가','a','2026-10-01','2026-10-01');
            INSERT INTO "Submissions" ("UserId","CardId","CourseId","Text","SubmittedAt","StudyDate") VALUES
                (1,1,1,'one','2026-10-17','2026-10-17'),
                (1,1,1,'two','2026-10-18','2026-10-18');
            """);

        await migrator.MigrateAsync();

        var ids = await db.Submissions.OrderBy(s => s.Id).Select(s => s.ClientId).ToListAsync();
        Assert.Equal(2, ids.Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, ids);
    }

    [Fact]
    public async Task Stop_after_round_leaves_existing_courses_without_a_reservation()
    {
        await using var db = Open();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration(db, "_SubmissionClientId"));
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Id","Subject","Email","Name","TimeZone","RolloverHour","CreatedAt") VALUES (1,'dev:a','a@test.dev','A','Asia/Seoul',4,'2026-10-01');
            INSERT INTO "Courses" ("Id","UserId","Name","DayCapacity","Direction","IsActive","AnchorProgress","AnchorDate","SortOrder","CreatedAt","UpdatedAt")
                VALUES (1,1,'c',100,0,1,93,'2026-10-17',1,'2026-10-01','2026-10-01');
            """);

        await migrator.MigrateAsync();

        var course = await db.Courses.SingleAsync();
        Assert.Equal((true, 93, "2026-10-17", null), (course.IsActive, course.AnchorProgress, course.AnchorDate, course.StopAfterRound));
    }

    /// <summary>DaysAsUnits 스키마(Sections, Items)에 Section 1개, Item 3개, Item 2의 제출 1개를 넣는다.</summary>
    private static Task SeedDaysAsUnitsAsync(DbContext db) =>
        db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Id","Subject","Email","Name","TimeZone","RolloverHour","CreatedAt") VALUES (1,'dev:a','a@test.dev','A','Asia/Seoul',4,'2026-10-01');
            INSERT INTO "Sections" ("Id","UserId","Name","DayCapacity","IsActive","AnchorDay","AnchorDate","SortOrder","CreatedAt","UpdatedAt")
                VALUES (1,1,'기본동사 get',100,1,96,'2026-10-17',1,'2026-10-01','2026-10-01');
            INSERT INTO "Items" ("Id","SectionId","Day","Position","Korean","English","CreatedAt","UpdatedAt") VALUES
                (1,1,1,1,'가','a','2026-10-01','2026-10-01'),
                (2,1,1,2,'나','b','2026-10-01','2026-10-01'),
                (3,1,2,1,'다','c','2026-10-01','2026-10-01');
            INSERT INTO "Submissions" ("UserId","ItemId","SectionId","Text","SubmittedAt","StudyDate") VALUES (1,2,1,'I go.','2026-10-17','2026-10-17');
            """);
}
