using System.Text.Json;

namespace Zea.SqlIntegration.Completion;

internal readonly record struct SsmsNativeCompletionTarget(int ProcessId, long ProcessStartedUtcTicks, long Window);

internal sealed record SsmsNativeCompletionEntry(SsmsNativeCompletionTarget Target, bool InitialEnabled, bool Changed);

internal enum SsmsNativeCompletionFocusState { StableOwnedButton, ReturningToOriginal, StableOriginal, ThirdParty }

internal readonly record struct SsmsNativeCompletionFocusObservation(long Window, uint ThreadId, uint ProcessId,
    long Focus, uint FocusedProcessId, string? RuntimeId);

internal static class SsmsNativeCompletionFocus
{
    internal static SsmsNativeCompletionFocusState Classify(SsmsNativeCompletionFocusObservation previous,
        SsmsNativeCompletionTarget target, string? toolbarRuntime, string? desktopRuntime, long desktopWindow,
        SsmsNativeCompletionFocusObservation observation)
    {
        if (observation.Window == previous.Window && observation.ThreadId == previous.ThreadId &&
            observation.ProcessId == previous.ProcessId && observation.Focus == previous.Focus &&
            observation.FocusedProcessId == previous.ProcessId && observation.RuntimeId == previous.RuntimeId)
            return SsmsNativeCompletionFocusState.StableOriginal;
        if (observation.Window == target.Window && observation.ProcessId == target.ProcessId &&
            observation.FocusedProcessId == target.ProcessId && toolbarRuntime is not null && observation.RuntimeId == toolbarRuntime)
            return SsmsNativeCompletionFocusState.StableOwnedButton;
        if (observation.Window == 0 || observation.Window == desktopWindow || observation.Window == previous.Window ||
            observation.Window == target.Window && (observation.Focus == 0 || observation.RuntimeId is null ||
                observation.RuntimeId == desktopRuntime || observation.RuntimeId == previous.RuntimeId))
            return SsmsNativeCompletionFocusState.ReturningToOriginal;
        return SsmsNativeCompletionFocusState.ThirdParty;
    }
}

internal sealed class SsmsNativeCompletionLease
{
    private const int MaximumEntries = 64;
    private const int MaximumJournalBytes = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _path;
    private Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry>? _entries;
    private string? _lastFailure;

    internal SsmsNativeCompletionLease(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Zea.Tweakr", "ssms-completion-leases.json");
    }

    internal bool TryRead(out IReadOnlyList<SsmsNativeCompletionEntry> entries)
    {
        if (!TryLoad())
        {
            entries = [];
            return false;
        }

        entries = _entries!.Values.ToArray();
        return true;
    }

    internal bool TryAcquire(SsmsNativeCompletionTarget target, bool enabled, out SsmsNativeCompletionEntry? entry)
    {
        entry = null;
        if (!TryLoad()) return false;
        if (_entries!.TryGetValue(target, out var existing))
        {
            entry = existing;
            if (!enabled || existing.Changed) return true;
            if (!TryMarkChanged(target)) return false;
            entry = _entries[target];
            return true;
        }

        if (_entries.Count >= MaximumEntries)
        {
            LogFailure("entryLimit");
            return false;
        }

        // SSMS shares this setting across its main windows.
        var sameProcess = _entries.Values.FirstOrDefault(candidate => candidate.Target.ProcessId == target.ProcessId &&
            candidate.Target.ProcessStartedUtcTicks == target.ProcessStartedUtcTicks);
        entry = new SsmsNativeCompletionEntry(target, sameProcess?.InitialEnabled ?? enabled,
            enabled || sameProcess?.Changed == true);
        var updated = new Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry>(_entries) { [target] = entry };
        return TrySave(updated);
    }

    internal bool TryMarkChanged(SsmsNativeCompletionTarget target)
    {
        if (!TryLoad() || !_entries!.TryGetValue(target, out var entry)) return false;
        if (entry.Changed) return true;
        var updated = new Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry>(_entries)
        {
            [target] = entry with { Changed = true }
        };
        return TrySave(updated);
    }

    internal bool TryRelease(SsmsNativeCompletionTarget target)
    {
        if (!TryLoad()) return false;
        if (!_entries!.ContainsKey(target)) return true;
        var updated = new Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry>(_entries);
        updated.Remove(target);
        return TrySave(updated);
    }

    private bool TryLoad()
    {
        if (_entries is not null) return true;
        try
        {
            if (!File.Exists(_path))
            {
                _entries = [];
                return true;
            }

            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaximumJournalBytes)
            {
                LogFailure("sizeLimit");
                return false;
            }

            var journal = JsonSerializer.Deserialize<Journal>(stream, JsonOptions);
            if (journal is not { Version: 1, Leases: not null } || journal.Leases.Length > MaximumEntries)
            {
                LogFailure("invalidJournal");
                return false;
            }

            var loaded = new Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry>();
            foreach (var entry in journal.Leases)
            {
                if (entry is null || entry.Target.ProcessId <= 0 || entry.Target.Window == 0 ||
                    entry.Target.ProcessStartedUtcTicks <= 0 || entry.Target.ProcessStartedUtcTicks > DateTime.MaxValue.Ticks ||
                    !loaded.TryAdd(entry.Target, entry))
                {
                    LogFailure("invalidEntry");
                    return false;
                }
            }

            _entries = loaded;
            _lastFailure = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            LogFailure("read", error);
            return false;
        }
    }

    private bool TrySave(Dictionary<SsmsNativeCompletionTarget, SsmsNativeCompletionEntry> updated)
    {
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new Journal(1, updated.Values.ToArray()), JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
            _entries = updated;
            _lastFailure = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFailure("write", error);
            return false;
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LogFailure("temporaryCleanup", error);
            }
        }
    }

    private void LogFailure(string reason, Exception? error = null)
    {
        var failure = reason + "/" + error?.GetType().Name;
        if (_lastFailure == failure) return;
        _lastFailure = failure;
        SqlTrace.Log($"completion.native.journalFailed reason={reason} exception={error?.GetType().Name ?? "none"}");
    }

    private sealed record Journal(int Version, SsmsNativeCompletionEntry[]? Leases);
}
