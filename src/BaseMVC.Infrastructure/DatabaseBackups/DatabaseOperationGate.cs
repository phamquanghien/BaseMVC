namespace BaseMVC.Infrastructure.DatabaseBackups;

public sealed class DatabaseOperationGate
{
    private readonly SemaphoreSlim _turnstile = new(1, 1);
    private readonly SemaphoreSlim _room = new(1, 1);
    private readonly SemaphoreSlim _readersLock = new(1, 1);
    private int _readers;

    public async Task<IAsyncDisposable> EnterReadAsync(CancellationToken cancellationToken)
    {
        await _turnstile.WaitAsync(cancellationToken);
        try
        {
            await _readersLock.WaitAsync(cancellationToken);
            try
            {
                if (_readers == 0)
                    await _room.WaitAsync(cancellationToken);
                _readers++;
            }
            finally
            {
                _readersLock.Release();
            }
        }
        finally
        {
            _turnstile.Release();
        }

        return new Lease(async () =>
        {
            await _readersLock.WaitAsync();
            try
            {
                if (--_readers == 0)
                    _room.Release();
            }
            finally
            {
                _readersLock.Release();
            }
        });
    }

    public async Task<IAsyncDisposable> EnterWriteAsync(CancellationToken cancellationToken)
    {
        await _turnstile.WaitAsync(cancellationToken);
        try
        {
            await _room.WaitAsync(cancellationToken);
        }
        catch
        {
            _turnstile.Release();
            throw;
        }

        return new Lease(() =>
        {
            _room.Release();
            _turnstile.Release();
            return Task.CompletedTask;
        });
    }

    private sealed class Lease(Func<Task> release) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await release();
    }
}
