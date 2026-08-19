namespace ExLlamaSharp.Server.Services;

/// <summary>
/// Exclusive GPU lock so EXL3 convert does not run while a model is generating (and vice versa).
/// </summary>
public sealed class GpuWorkLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsBusy => _gate.CurrentCount == 0;

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    public bool TryAcquire(out IDisposable? handle)
    {
        if (_gate.Wait(0))
        {
            handle = new Releaser(_gate);
            return true;
        }

        handle = null;
        return false;
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
