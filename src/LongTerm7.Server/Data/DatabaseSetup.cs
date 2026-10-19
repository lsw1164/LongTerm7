using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LongTerm7.Server.Data;

public static class DatabaseSetup
{
    /// <summary>Database:Provider가 Postgres면 Npgsql, 아니면 SQLite. 연결 문자열은 ConnectionStrings:Default.</summary>
    public static IServiceCollection AddAppDatabase(this IServiceCollection services, IConfiguration config)
    {
        if (string.Equals(config["Database:Provider"], "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            services.AddDbContext<AppDbContext, PostgresAppDbContext>((sp, o) => o.UseNpgsql(ConnectionString(sp)));
        }
        else
        {
            services.AddDbContext<AppDbContext, SqliteAppDbContext>((sp, o) => o.UseSqlite(ConnectionString(sp) ?? "Data Source=longterm7.db"));
        }
        return services;
    }

    // 테스트가 WebApplicationFactory로 설정을 바꿀 수 있도록 요청 시점에 읽는다.
    private static string? ConnectionString(IServiceProvider sp) => sp.GetRequiredService<IConfiguration>().GetConnectionString("Default");
}

// dotnet ef migrations add <Name> --context SqliteAppDbContext -o Data/Migrations/Sqlite
public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteAppDbContext>
{
    public SqliteAppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite("Data Source=design-time.db").Options);
}

// dotnet ef migrations add <Name> --context PostgresAppDbContext -o Data/Migrations/Postgres
public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<PostgresAppDbContext>
{
    public PostgresAppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresAppDbContext>().UseNpgsql("Host=localhost;Database=longterm7").Options);
}
