using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using BaseMVC.Infrastructure.Persistence;

namespace BaseMVC.Infrastructure.Tests.Persistence;

public sealed class ItExamResultClassificationMigrationTests
{
    [Fact]
    public async Task Migration_discards_new_classification_and_renames_note_to_classification()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new ApplicationDbContext(options);
        var migrator = db.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261218041754_AddItExamResultClassification");

        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "ItExamResults"
                ("Id", "ExamId", "StudentId", "CreatedAtUtc", "Classification", "Note")
            VALUES
                (1, 1, 1, '2026-12-18T00:00:00+00:00', 'Giá trị mới bị bỏ', 'Đạt');
            """);

        await migrator.MigrateAsync("20261218073800_RepairItExamResultClassification");

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT "Classification"
            FROM "ItExamResults"
            WHERE "Id" = 1;
            """;
        Assert.Equal("Đạt", await command.ExecuteScalarAsync());

        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ItExamResults') WHERE name = 'Note';";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }
}
