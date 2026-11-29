using System.Reflection;
using Zea.SqlIntegration.Completion;

internal static class HostSchedulingChecks
{
    internal static async Task RunAsync()
    {
        using var host = new SqlCompletionHost();
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var cleanedUp = false;
        var queuedRan = false;
        var schedule = typeof(SqlCompletionHost).GetMethod("Schedule", BindingFlags.NonPublic | BindingFlags.Instance)!
            .MakeGenericMethod(typeof(bool));
        Func<CancellationToken, bool> operation = _ =>
        {
            entered.Set();
            try { return release.Wait(TimeSpan.FromSeconds(10)); }
            finally { cleanedUp = true; }
        };
        var running = (Task<bool>)schedule.Invoke(host, [operation, false, false, cancellation.Token, true, null])!;
        try
        {
            if (!entered.Wait(TimeSpan.FromSeconds(2))) throw new Exception("Edit did not enter worker.");
            Func<CancellationToken, bool> queued = _ => queuedRan = true;
            var pending = (Task<bool>)schedule.Invoke(host, [queued, false, false, cancellation.Token, true, null])!;
            cancellation.Cancel();
            await Task.Delay(50);
            if (running.IsCompleted || cleanedUp) throw new Exception("Cancellation returned before dispatched edit cleanup.");
            if (await pending.WaitAsync(TimeSpan.FromSeconds(1)) || queuedRan)
                throw new Exception("Cancelled queued edit was dispatched.");
        }
        finally { release.Set(); }
        if (!await running.WaitAsync(TimeSpan.FromSeconds(2)) || !cleanedUp)
            throw new Exception("Dispatched edit did not finish cleanup before returning.");

        var hostId = (Guid)typeof(SqlCompletionHost).GetField("_hostId", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(host)!;
        var foreignSnapshot = new SqlEditorSnapshot(1, 2, "editor", "", 0, 0, 0, "postgres", new(0, 0, 1, 16), null);
        if (host.TryReadNativeCaretBounds(foreignSnapshot, out _))
            throw new Exception("A native caret read accepted a snapshot from another host.");
        if (host.TryReadNativeCaretBounds(foreignSnapshot with { HostId = hostId }, out _))
            throw new Exception("A native caret read accepted a snapshot without its captured editor focus.");
        var proof = new SqlNativeCompletionProof(1, 2, 3) { HostId = hostId };
        using (var otherHost = new SqlCompletionHost())
        {
            if (!host.IsNativeCompletionProofCurrent(proof) || otherHost.IsNativeCompletionProofCurrent(proof))
                throw new Exception("An SSMS native completion proof is not bound to its owning host.");
        }
        var unavailableProcess = new SqlEditorSnapshot(1, uint.MaxValue, "editor", "", 0, 0, 0, "tsql", new(0, 0, 1, 16), null)
        {
            HostId = hostId
        };
        if (await host.CaptureCatalogAsync(unavailableProcess) is not SqlCatalogCaptureOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.QueryFailed })
            throw new Exception("A catalog provider failure was reported as an unsupported editor transport.");
    }
}
