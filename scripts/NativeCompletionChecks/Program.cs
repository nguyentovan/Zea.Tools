using Zea.SqlIntegration.Completion;

var directory = Path.Combine(Path.GetTempPath(), "Zea.NativeCompletionChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "leases.json");
    var target = new SsmsNativeCompletionTarget(1234, DateTime.UtcNow.Ticks, 123);
    var lease = new SsmsNativeCompletionLease(path);
    Require(lease.TryAcquire(target, enabled: true, out var initial) &&
        initial is { InitialEnabled: true, Changed: true }, "enabled state is journaled before a command");

    var restarted = new SsmsNativeCompletionLease(path);
    Require(restarted.TryRead(out var abandoned) && abandoned.Single() is { InitialEnabled: true, Changed: true },
        "a restart adopts the abandoned ownership");
    Require(restarted.TryAcquire(target, enabled: false, out var adopted) &&
        adopted is { InitialEnabled: true, Changed: true }, "the suppressed state does not replace the initial preference");

    var secondWindow = target with { Window = 456 };
    Require(restarted.TryAcquire(secondWindow, enabled: false, out var inherited) &&
        inherited is { InitialEnabled: true, Changed: true }, "another window keeps the same process preference");
    Require(restarted.TryRelease(target) && restarted.TryRelease(secondWindow) && restarted.TryRelease(target),
        "release is safe to repeat");
    Require(new SsmsNativeCompletionLease(path).TryRead(out var released) && released.Count == 0,
        "verified restoration leaves no persisted lease");

    Require(restarted.TryAcquire(target, enabled: false, out var disabled) &&
        disabled is { InitialEnabled: false, Changed: false }, "an initially disabled preference is retained");
    var disabledRestart = new SsmsNativeCompletionLease(path);
    Require(disabledRestart.TryAcquire(target, enabled: true, out var suppressedAgain) &&
        suppressedAgain is { InitialEnabled: false, Changed: true },
        "disabling a later native re-enable preserves the original disabled preference");

    var reusedProcess = target with { ProcessStartedUtcTicks = target.ProcessStartedUtcTicks + 1, Window = 789 };
    Require(disabledRestart.TryAcquire(reusedProcess, enabled: true, out var reused) && reused!.InitialEnabled,
        "a reused PID starts with its own preference");
    using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        Require(!new SsmsNativeCompletionLease(path).TryRead(out _), "a locked journal fails without guessing ownership");
    }

    var beforeFailure = File.ReadAllText(path);
    using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Require(!disabledRestart.TryRelease(target), "a failed journal replacement retains ownership");
    }
    Require(File.ReadAllText(path) == beforeFailure && disabledRestart.TryRead(out var retained) &&
        retained.Any(entry => entry.Target == target), "failed release keeps both memory and disk unchanged");

    File.WriteAllText(path + ".interrupted.tmp", "incomplete temporary journal");
    Require(new SsmsNativeCompletionLease(path).TryRead(out var afterInterruptedWrite) && afterInterruptedWrite.Count == 2,
        "an interrupted temporary write does not replace the committed journal");

    var corruptPath = Path.Combine(directory, "corrupt.json");
    const string corrupt = "{\"version\":1,\"leases\":[";
    File.WriteAllText(corruptPath, corrupt);
    Require(!new SsmsNativeCompletionLease(corruptPath).TryAcquire(target, enabled: true, out _) &&
        File.ReadAllText(corruptPath) == corrupt, "a malformed journal is retained without an untracked change");

    var blockedDirectory = Path.Combine(directory, "blocked");
    File.WriteAllText(blockedDirectory, "file");
    var blocked = new SsmsNativeCompletionLease(Path.Combine(blockedDirectory, "leases.json"));
    Require(!blocked.TryAcquire(target, enabled: true, out _) && blocked.TryRead(out var unowned) && unowned.Count == 0,
        "an unwritable journal never creates an in-memory lease");

    CheckFocusReturnTransitions(target);
    Console.WriteLine("PASS. Native completion journal recovery checks completed without controlling SSMS.");
}
finally
{
    Zea.SqlIntegration.SqlTrace.Complete();
    Directory.Delete(directory, recursive: true);
}

static void Require(bool condition, string behavior)
{
    if (!condition) throw new InvalidOperationException(behavior);
    Console.WriteLine("PASS. " + behavior + ".");
}

static void CheckFocusReturnTransitions(SsmsNativeCompletionTarget target)
{
    var original = new SsmsNativeCompletionFocusObservation(100, 10, 10, 101, 10, "editor");
    var toolbar = new SsmsNativeCompletionFocusObservation(target.Window, 20, (uint)target.ProcessId, 201,
        (uint)target.ProcessId, "toolbar");
    var returning = new[]
    {
        toolbar,
        toolbar with { Window = 0, Focus = 0, FocusedProcessId = 0, RuntimeId = "desktop" },
        original with { Focus = 0, FocusedProcessId = 0, RuntimeId = "desktop" },
        original with { RuntimeId = "desktop" },
        original
    };
    SsmsNativeCompletionFocusState Classify(SsmsNativeCompletionFocusObservation observed) =>
        SsmsNativeCompletionFocus.Classify(original, target, "toolbar", "desktop", 1, observed);
    Require(returning.Select(Classify).SequenceEqual(new[]
    {
        SsmsNativeCompletionFocusState.StableOwnedButton,
        SsmsNativeCompletionFocusState.ReturningToOriginal,
        SsmsNativeCompletionFocusState.ReturningToOriginal,
        SsmsNativeCompletionFocusState.ReturningToOriginal,
        SsmsNativeCompletionFocusState.StableOriginal
    }), "focus return tolerates the observed zero-window, zero-focus, and desktop transitions before settling");
    Require(Classify(original with { Window = 999, ProcessId = 999, FocusedProcessId = 999, RuntimeId = "another-app" }) ==
        SsmsNativeCompletionFocusState.ThirdParty, "focus on another application ends ownership");
    Require(Classify(toolbar with { RuntimeId = "another-control" }) == SsmsNativeCompletionFocusState.ThirdParty,
        "another SSMS control does not inherit the toolbar focus ownership");
    Require(Classify(original with { Focus = 0 }) == SsmsNativeCompletionFocusState.ReturningToOriginal,
        "the original UIA identity does not hide an unfinished native focus transition");
    Require(SsmsNativeCompletionFocus.Classify(original, target, null, "desktop", 1, toolbar) ==
        SsmsNativeCompletionFocusState.ThirdParty, "an unknown toolbar identity never claims focus ownership");
}
