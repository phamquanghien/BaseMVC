namespace BaseMVC.Application.DatabaseBackups;

public interface IDatabaseBackupService
{
    Task<Stream> CreateBackupAsync(string? actorUserId, CancellationToken cancellationToken);
    Task<RestoreDatabaseResult> RestoreAsync(Stream database, string? actorUserId, CancellationToken cancellationToken);
}
