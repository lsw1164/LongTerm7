using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Data;

/// <summary>
/// provider와 무관한 모델. 마이그레이션이 provider마다 달라서 실제로는 아래 두 하위 클래스 가운데 하나를 쓴다 (Database:Provider).
/// </summary>
public abstract class AppDbContext(DbContextOptions options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<Submission> Submissions => Set<Submission>();

    // 컨테이너가 다시 떠도 로그인 쿠키가 유지되도록 Data Protection 키를 DB에 둔다.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.Subject).IsUnique();
            e.Property(u => u.Subject).HasMaxLength(255);
            e.Property(u => u.Email).HasMaxLength(320);
            e.Property(u => u.Name).HasMaxLength(200);
            e.Property(u => u.PictureUrl).HasMaxLength(1000);
            e.Property(u => u.TimeZone).HasMaxLength(64);
        });

        b.Entity<Course>(e =>
        {
            e.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.UserId, c.Name }).IsUnique();
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.AnchorDate).HasMaxLength(10);
        });

        b.Entity<Card>(e =>
        {
            e.HasOne(c => c.Course).WithMany(c => c.Cards).HasForeignKey(c => c.CourseId).OnDelete(DeleteBehavior.Cascade);
            // 순서를 바꿀 때 잠깐 겹치므로 unique로 두지 않는다. 빈틈 없는 1..n은 코드가 지킨다.
            e.HasIndex(c => new { c.CourseId, c.Day, c.Position });
            e.Property(c => c.Korean).HasMaxLength(2000);
            e.Property(c => c.English).HasMaxLength(2000);
            e.Property(c => c.Note).HasMaxLength(2000);
        });

        b.Entity<Submission>(e =>
        {
            e.HasOne(s => s.Card).WithMany(c => c.Submissions).HasForeignKey(s => s.CardId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.CardId, s.Id });
            e.HasIndex(s => new { s.CourseId, s.StudyDate });
            e.HasIndex(s => new { s.UserId, s.ClientId }).IsUnique();
            e.Property(s => s.Text).HasMaxLength(2000);
            e.Property(s => s.StudyDate).HasMaxLength(10);
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // SQLite는 DateTime의 Kind를 잃는다. 읽을 때 UTC로 표시해서 JSON에 Z가 붙게 한다.
        c.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }
}

internal sealed class UtcDateTimeConverter()
    : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

public sealed class SqliteAppDbContext(DbContextOptions<SqliteAppDbContext> options) : AppDbContext(options);

public sealed class PostgresAppDbContext(DbContextOptions<PostgresAppDbContext> options) : AppDbContext(options);
