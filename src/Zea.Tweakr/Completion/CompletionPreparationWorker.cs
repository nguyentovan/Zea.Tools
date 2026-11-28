using Zea.SqlFormat.Completion;

namespace Zea.Tweakr;

internal sealed class CompletionPreparationWorker<TRequest>(
    Func<TRequest, CancellationToken, Task<PreparedCompletion>> prepare,
    Func<TRequest, bool> isCurrent,
    Action<TRequest, PreparedCompletion> publish,
    Action<Exception> failed,
    CancellationToken lifetime) where TRequest : class
{
    private readonly SemaphoreSlim _engine = new(1);
    private TRequest? _pending;
    private bool _running;

    internal Task Operation { get; private set; } = Task.CompletedTask;

    internal void Request(TRequest request)
    {
        if (lifetime.IsCancellationRequested) return;
        _pending = request;
        if (_running) return;
        _running = true;
        Operation = RunAsync();
    }

    internal void ClearPending() => _pending = null;

    internal async Task<PreparedCompletion?> PrepareAsync(TRequest request, CancellationToken token)
    {
        if (token.IsCancellationRequested || lifetime.IsCancellationRequested || !isCurrent(request)) return null;
        await _engine.WaitAsync(lifetime);
        try
        {
            if (token.IsCancellationRequested || !isCurrent(request) || lifetime.IsCancellationRequested) return null;
            return await prepare(request, lifetime);
        }
        finally { _engine.Release(); }
    }

    private async Task RunAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested && _pending is { } request)
            {
                _pending = null;
                try
                {
                    var result = await PrepareAsync(request, lifetime);
                    if (result is not null && isCurrent(request)) publish(request, result);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                catch (Exception error) { failed(error); }
            }
        }
        finally { _running = false; }
    }
}
