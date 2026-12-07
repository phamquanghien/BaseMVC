using MediatR;

namespace BaseMVC.Application.DatabaseBackups;

public sealed class DownloadDatabaseBackupHandler(IDatabaseBackupService service)
    : IRequestHandler<DownloadDatabaseBackupQuery, Stream>
{
    public Task<Stream> Handle(DownloadDatabaseBackupQuery request, CancellationToken cancellationToken) =>
        service.CreateBackupAsync(request.ActorUserId, cancellationToken);
}

public sealed class RestoreDatabaseHandler(IDatabaseBackupService service)
    : IRequestHandler<RestoreDatabaseCommand, RestoreDatabaseResult>
{
    public Task<RestoreDatabaseResult> Handle(RestoreDatabaseCommand request, CancellationToken cancellationToken) =>
        service.RestoreAsync(request.Database, request.ActorUserId, cancellationToken);
}
