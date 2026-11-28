using Avalonia.Threading;

namespace Zea.SqlIntegration.Completion;

internal sealed class CompletionClipboardLease
{
    private static int _shutdownStarted;
    private readonly SqlClipboard _clipboard;
    private bool _restored;

    static CompletionClipboardLease()
    {
        Dispatcher.UIThread.ShutdownStarted += (_, _) => Volatile.Write(ref _shutdownStarted, 1);
    }

    private CompletionClipboardLease(SqlClipboard clipboard, uint sequence)
    {
        _clipboard = clipboard;
        Sequence = sequence;
    }

    public uint Sequence { get; }

    public static Task<CompletionClipboardLease> PublishAsync(string text, CancellationToken cancellationToken)
    {
        var dispatcher = Dispatcher.UIThread;
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return Task.FromException<CompletionClipboardLease>(
                new InvalidOperationException("The UI dispatcher is shutting down."));
        }

        return dispatcher.InvokeAsync<CompletionClipboardLease>(async () =>
        {
            dispatcher.VerifyAccess();
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                throw new InvalidOperationException("The UI dispatcher is shutting down.");
            }

            var clipboard = await SqlClipboard.Capture(cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Volatile.Read(ref _shutdownStarted) != 0)
                {
                    throw new InvalidOperationException("The UI dispatcher is shutting down.");
                }

                await clipboard.SetText(text, clipboard.OriginalSequence, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                return clipboard.ManagedSequence is uint sequence
                    ? new CompletionClipboardLease(clipboard, sequence)
                    : throw new InvalidOperationException("Clipboard ownership changed before completion paste.");
            }
            catch
            {
                try
                {
                    await clipboard.Restore();
                }
                finally
                {
                    dispatcher.VerifyAccess();
                    clipboard.Dispose();
                }

                throw;
            }
        }, DispatcherPriority.Send);
    }

    public Task RestoreAsync()
    {
        var dispatcher = Dispatcher.UIThread;
        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return Task.FromException(new InvalidOperationException("The UI dispatcher is shutting down."));
        }

        return dispatcher.InvokeAsync(async () =>
        {
            dispatcher.VerifyAccess();
            if (_restored)
            {
                return;
            }

            _restored = true;
            try
            {
                await _clipboard.Restore();
            }
            finally
            {
                dispatcher.VerifyAccess();
                _clipboard.Dispose();
            }
        }, DispatcherPriority.Send);
    }
}
