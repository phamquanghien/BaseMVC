using MediatR;

namespace BaseMVC.Application.DatabaseBackups;

public sealed record DownloadDatabaseBackupQuery(string? ActorUserId) : IRequest<Stream>;

public sealed record RestoreDatabaseCommand(Stream Database, string? ActorUserId) : IRequest<RestoreDatabaseResult>;

public sealed record RestoreDatabaseResult(bool Succeeded, string? Error = null, bool AuditFailed = false);
