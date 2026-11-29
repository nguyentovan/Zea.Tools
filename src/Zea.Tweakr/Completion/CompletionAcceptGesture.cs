namespace Zea.Tweakr;

internal sealed class CompletionAcceptGesture<T> where T : class
{
    private Pending? _pending;
    internal bool IsPending => Volatile.Read(ref _pending) is not null;
    internal bool Owns(int key) => Volatile.Read(ref _pending)?.Key == key;

    internal bool Press(int key, nint window, T context, long generation)
    {
        var pending = Volatile.Read(ref _pending);
        return pending is not null ? pending.Key == key :
            Interlocked.CompareExchange(ref _pending, new Pending(key, window, context, generation), null) is null;
    }

    internal T? Release(int key, nint window, T? current, long generation, bool eligible)
    {
        var pending = Volatile.Read(ref _pending);
        if (pending is null || pending.Key != key ||
            !ReferenceEquals(Interlocked.CompareExchange(ref _pending, null, pending), pending)) return null;
        return pending.Window == window &&
            pending.Generation == generation && ReferenceEquals(pending.Context, current) && eligible
            ? pending.Context : null;
    }

    internal void Cancel() => Interlocked.Exchange(ref _pending, null);
    private sealed record Pending(int Key, nint Window, T Context, long Generation);
}
