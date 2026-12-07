using BaseMVC.Application.DatabaseBackups;
using BaseMVC.Infrastructure.Auditing;
using BaseMVC.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BaseMVC.Infrastructure.DatabaseBackups;

public sealed class DatabaseBackupService(
    ApplicationDbContext dbContext,
    IAuditLogWriter audit,
    ILogger<DatabaseBackupService> logger) : IDatabaseBackupService
{
    public async Task<Stream> CreateBackupAsync(string? actorUserId, CancellationToken cancellationToken)
    {
        var path = CreateTemporaryFile();
        try
        {
            var source = GetDatabaseConnection();
            await dbContext.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                await using var target = OpenTemporaryDatabase(path, SqliteOpenMode.ReadWrite);
                await target.OpenAsync(cancellationToken);
                source.BackupDatabase(target);
                if (!await IsIntegrityValidAsync(target, cancellationToken))
                    throw new InvalidOperationException("The generated database backup failed its integrity check.");
            }
            finally
            {
                await dbContext.Database.CloseConnectionAsync();
            }

            await audit.WriteAsync(AuditEventType.DatabaseBackup, AuditOutcome.Succeeded,
                actorUserId, cancellationToken: cancellationToken);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Database backup failed for actor {ActorUserId}.", actorUserId);
            File.Delete(path);
            await RecordFailureAsync(AuditEventType.DatabaseBackup, actorUserId);
            throw;
        }
    }

    public async Task<RestoreDatabaseResult> RestoreAsync(
        Stream database, string? actorUserId, CancellationToken cancellationToken)
    {
        var path = CreateTemporaryFile();
        var restored = false;
        try
        {
            await using (var file = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.None, 81920, true))
                await database.CopyToAsync(file, cancellationToken);

            var target = GetDatabaseConnection();
            await dbContext.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                await using var source = OpenTemporaryDatabase(path, SqliteOpenMode.ReadOnly);
                bool compatible;
                try
                {
                    await source.OpenAsync(cancellationToken);
                    await using var trustedSchema = source.CreateCommand();
                    trustedSchema.CommandText = "PRAGMA trusted_schema = OFF;";
                    await trustedSchema.ExecuteNonQueryAsync(cancellationToken);
                    compatible = await IsIntegrityValidAsync(source, cancellationToken)
                        && await HasMatchingSchemaAsync(source, target, cancellationToken)
                        && await HasValidForeignKeysAsync(source, cancellationToken);
                }
                catch (SqliteException exception)
                {
                    logger.LogWarning(exception, "The uploaded database could not be validated.");
                    compatible = false;
                }

                if (!compatible)
                {
                    await audit.WriteAsync(AuditEventType.DatabaseRestore, AuditOutcome.Failed,
                        actorUserId, cancellationToken: cancellationToken);
                    return new RestoreDatabaseResult(false, "File không toàn vẹn hoặc không tương thích với cơ sở dữ liệu hiện tại.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                source.BackupDatabase(target);
                restored = true;
            }
            finally
            {
                await dbContext.Database.CloseConnectionAsync();
            }

            logger.LogWarning("Database restore completed by actor {ActorUserId}; prior data and audit history were replaced.", actorUserId);
            try
            {
                await audit.WriteAsync(AuditEventType.DatabaseRestore, AuditOutcome.Succeeded,
                    actorUserId, cancellationToken: CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Database was restored, but the restore audit entry could not be written.");
                return new RestoreDatabaseResult(true, AuditFailed: true);
            }
            return new RestoreDatabaseResult(true);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Database restore failed for actor {ActorUserId}. Replacement completed: {Restored}.",
                actorUserId, restored);
            if (!restored)
                await RecordFailureAsync(AuditEventType.DatabaseRestore, actorUserId);
            throw;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private async Task RecordFailureAsync(AuditEventType eventType, string? actorUserId)
    {
        try
        {
            await audit.WriteAsync(eventType, AuditOutcome.Failed, actorUserId, cancellationToken: CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not write audit entry for failed {EventType}.", eventType);
        }
    }

    private SqliteConnection GetDatabaseConnection()
    {
        if (dbContext.Database.GetDbConnection() is not SqliteConnection connection
            || string.IsNullOrWhiteSpace(connection.DataSource)
            || connection.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
            || new SqliteConnectionStringBuilder(connection.ConnectionString).Mode == SqliteOpenMode.Memory
            || connection.DataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Database backup and restore require a file-backed SQLite database.");
        return connection;
    }

    private static string CreateTemporaryFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"basemvc-{Guid.NewGuid():N}.db");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        return path;
    }

    private static SqliteConnection OpenTemporaryDatabase(string path, SqliteOpenMode mode) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());

    private static async Task<bool> IsIntegrityValidAsync(SqliteConnection connection, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        return string.Equals(await command.ExecuteScalarAsync(token) as string, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> HasValidForeignKeysAsync(SqliteConnection connection, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await command.ExecuteReaderAsync(token);
        return !await reader.ReadAsync(token);
    }

    private static async Task<bool> HasMatchingSchemaAsync(
        SqliteConnection source, SqliteConnection target, CancellationToken token)
    {
        const string schemaQuery = """
            SELECT type, name, tbl_name, coalesce(sql, '')
            FROM sqlite_master
            WHERE name NOT LIKE 'sqlite_%'
            ORDER BY type, name;
            """;
        const string migrationQuery = """SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";""";
        return (await ReadRowsAsync(source, schemaQuery, token)).SequenceEqual(await ReadRowsAsync(target, schemaQuery, token))
            && (await ReadRowsAsync(source, migrationQuery, token)).SequenceEqual(await ReadRowsAsync(target, migrationQuery, token));
    }

    private static async Task<List<string>> ReadRowsAsync(SqliteConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<string>();
        while (await reader.ReadAsync(token))
        {
            var fields = new string[reader.FieldCount];
            for (var index = 0; index < fields.Length; index++)
                fields[index] = reader.GetString(index);
            rows.Add(string.Join('\0', fields));
        }
        return rows;
    }
}
