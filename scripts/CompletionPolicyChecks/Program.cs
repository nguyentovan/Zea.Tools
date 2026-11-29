using Zea.Tweakr;
using Zea.SqlIntegration.Completion;
using System.Reflection;

var checks = 0;
var work = new CompletionWorkPolicy();
work.Request(CompletionCaptureIntent.Automatic, 0);
Require(Ready(0), "The first automatic request must be ready immediately.");
Require(!work.Ready(0, true, false, false, false, inputReleased: false),
    "An edit still being delivered to the native editor must wait for release.");
Require(Ready(0), "Input release must make automatic completion ready without a quiet period.");
Require(Ready(0, HotkeyModifiers.Shift), "The first uppercase automatic completion must not wait for Shift release.");
Require(!work.Ready(0, true, false, false, false, inputReleased: false, modifiers: HotkeyModifiers.Shift),
    "Shift typing must still wait for the edit key to reach the native editor.");
foreach (var modifiers in new[] { HotkeyModifiers.Control, HotkeyModifiers.Alt, HotkeyModifiers.Windows, HotkeyModifiers.Control | HotkeyModifiers.Shift })
    Require(!Ready(0, modifiers), "Automatic completion must wait for command modifiers to be released.");
work.Request(CompletionCaptureIntent.Automatic, 80);
work.Request(CompletionCaptureIntent.Automatic, 150);
Require(Ready(150), "The latest automatic request must remain ready during a typing burst.");
Require(work.TakeCapture() == CompletionCaptureIntent.Automatic, "A later confirmation must preserve automatic display intent.");
Require(work.TakeCapture() is null, "A burst must dispatch only once.");
Require(work.Pending is null && !work.NativeDirty, "Idle state must contain no recurring provider work.");
Require(!Ready(400), "Idle state must not dispatch phantom work.");
work.Request(CompletionCaptureIntent.Discover, 500);
work.Request(CompletionCaptureIntent.Manual, 510);
Require(Ready(510), "Manual completion must bypass quiet delay.");
Require(!Ready(510, HotkeyModifiers.Shift), "Manual completion must wait for every modifier to be released.");
work.Request(CompletionCaptureIntent.Automatic, 520);
Require(work.Pending == CompletionCaptureIntent.Manual && Ready(520), "A coalesced confirmation must preserve explicit manual intent.");
work.Request(CompletionCaptureIntent.Discover, 530);
Require(work.Pending == CompletionCaptureIntent.Discover && !Ready(779), "Escape after typing or manual completion must replace display intent and wait for quiet.");
Require(!Ready(780, HotkeyModifiers.Shift), "Discovery must wait for Shift release after the quiet period.");
Require(work.TakeCapture() == CompletionCaptureIntent.Discover, "Dismissal discovery must not reopen the popup.");
work.Request(CompletionCaptureIntent.Automatic, 540);
work.Request(CompletionCaptureIntent.Discover, 550);
Require(work.Pending == CompletionCaptureIntent.Discover, "Caret navigation must supersede a pending automatic popup.");
Require(!work.Ready(1000, false, false, false, false), "Disabled completion must not submit work.");
Require(!work.Ready(1000, true, true, false, false), "Metadata command ownership must block speculation.");
Require(!work.Ready(1000, true, false, true, false), "Commit ownership must block speculation.");
Require(!work.Ready(1000, true, false, false, true), "An occupied provider lane must block another speculative request.");
work.Clear();
Require(work.Pending is null, "Dismissal must remove stale pending work.");
work.NativeDirty = true;
Require(work.NativeDirty, "Native preference checks must be explicit dirty work.");
work.Request(CompletionCaptureIntent.Automatic, 1000);
Require(Ready(1000), "Native preference maintenance must not delay an automatic capture.");
work.TakeCapture();
Require(!Ready(1249) && Ready(1250), "Pending native preference maintenance must retain its quiet period.");
Require(!Ready(1250, HotkeyModifiers.Shift), "Native preference maintenance must wait for Shift release after the automatic capture is consumed.");
work.NativeDirty = false;
Require(!Ready(1250), "Completed native maintenance must leave no recurring provider work.");
var popupRetry = new CompletionWorkPolicy();
popupRetry.RetryAutomaticAfterModifierRelease(1250);
Require(popupRetry.Pending == CompletionCaptureIntent.Automatic &&
    !popupRetry.Ready(1250, true, false, false, false, modifiers: HotkeyModifiers.Shift),
    "A guarded popup rejection must preserve one automatic retry without spinning while Shift is held.");
Require(popupRetry.Ready(1250, true, false, false, false),
    "Modifier release must make the guarded popup retry immediately ready.");
Require(popupRetry.TakeCapture() == CompletionCaptureIntent.Automatic && popupRetry.TakeCapture() is null,
    "The popup retry must dispatch only once after release.");
popupRetry.RetryAutomaticAfterModifierRelease(1250);
popupRetry.Request(CompletionCaptureIntent.Automatic, 1260);
Require(popupRetry.Ready(1260, true, false, false, false, modifiers: HotkeyModifiers.Shift),
    "New typing must be eligible for its own automatic capture while Shift is held.");
popupRetry.RetryAutomaticAfterModifierRelease(1260);
popupRetry.Request(CompletionCaptureIntent.Discover, 1270);
Require(popupRetry.TakeCapture() == CompletionCaptureIntent.Discover,
    "Dismissal discovery must replace a guarded automatic popup retry.");
popupRetry.RetryAutomaticAfterModifierRelease(1270);
popupRetry.Clear();
Require(!popupRetry.Ready(2000, true, false, false, false) && popupRetry.TakeCapture() is null,
    "Dismissal must clear the guarded popup retry.");
work.Request(CompletionCaptureIntent.Automatic, 2000);
work.Clear();
Require(work.TakeCapture() is null, "Commit cancellation must prevent a trailing confirmation dispatch.");
work.RequestRestore(0);
Require(work.RestoreReady(0, false, false, false), "Disabling must request native preference restoration.");
work.CompleteRestore(false, 0);
Require(work.RestorePending && !work.RestoreReady(499, false, false, false), "A deferred or failed restore must remain pending without spinning.");
Require(work.RestoreReady(500, false, false, false), "A held-modifier failure must become eligible for retry.");
Require(!work.RestoreReady(500, false, true, false), "Metadata command ownership must defer restoration retries.");
Require(!work.RestoreReady(500, false, false, true), "A running host operation must defer restoration retries.");
Require(!work.RestoreReady(500, true, false, false), "Enabled completion must not restore its active preference lease.");
var retryAt = 500L;
for (var i = 0; i < 30; i++)
{
    work.CompleteRestore(false, retryAt);
    Require(work.RestorePending && work.RestoreAt > retryAt && work.RestoreAt - retryAt <= 5000,
        "Repeated provider failures must retain restoration with a bounded retry interval.");
    retryAt = work.RestoreAt;
}
work.CompleteRestore(true, retryAt);
Require(!work.RestorePending && !work.RestoreReady(retryAt + 10000, false, false, false), "Verified restoration must stop retries.");
work.RequestRestore(100000);
work.CancelRestore();
Require(!work.RestorePending, "Re-enabling completion must cancel disabled-state retry intent.");
using (var host = new SqlCompletionHost())
using (var release = new ManualResetEventSlim())
using (var entered = new ManualResetEventSlim())
using (var cancellation = new CancellationTokenSource())
{
    var schedule = typeof(SqlCompletionHost).GetMethod("Schedule", BindingFlags.Instance | BindingFlags.NonPublic)!
        .MakeGenericMethod(typeof(bool));
    Func<CancellationToken, bool> provider = _ =>
    {
        entered.Set();
        return release.Wait(TimeSpan.FromSeconds(10));
    };
    var running = (Task<bool>)schedule.Invoke(host, [provider, false, false, cancellation.Token, true, null])!;
    try
    {
        Require(entered.Wait(TimeSpan.FromSeconds(2)), "The speculative request must enter the actual host worker.");
        cancellation.Cancel();
        await Task.Delay(50);
        Require(!running.IsCompleted, "Cancelling dispatched speculation must retain ownership until the provider returns.");
        for (var i = 0; i < 10; i++) work.Request(CompletionCaptureIntent.Automatic, 3000 + i * 10);
        Require(!work.Ready(5000, true, false, false, !running.IsCompleted), "Repeated input must not grow the provider queue while cancelled work is still running.");
    }
    finally { release.Set(); }
    Require(await running.WaitAsync(TimeSpan.FromSeconds(2)), "Provider completion must release the occupied lane.");
    Require(work.Ready(3090, true, false, false, !running.IsCompleted),
        "The latest coalesced request must be ready as soon as the provider returns, without a timer tick.");
    Require(work.TakeCapture() == CompletionCaptureIntent.Automatic && work.TakeCapture() is null,
        "The accumulated burst must dispatch once after provider completion.");
}
var gesture = new CompletionAcceptGesture<object>();
var session = new object();
Require(gesture.Press(0x0D, 1, session, 7), "Enter down must own its acceptance gesture.");
var commits = 0;
await Task.Delay(80);
Require(gesture.IsPending && commits == 0, "Holding physical Enter for 80 ms must not start a commit before release.");
Require(gesture.Press(0x0D, 1, session, 7) && gesture.Owns(0x0D), "Auto-repeat must remain owned without committing.");
if (gesture.Release(0x0D, 1, session, 7, true) is not null) commits++;
Require(commits == 1 && !gesture.IsPending, "The matching Enter release must commit exactly once.");
Require(gesture.Release(0x0D, 1, session, 7, true) is null, "Duplicate key-up must not commit again.");
gesture.Press(0x09, 1, session, 8);
Require(gesture.Release(0x09, 2, session, 8, true) is null, "Release outside the originating window must cancel Tab acceptance.");
gesture.Press(0x09, 1, session, 8);
Require(gesture.Release(0x09, 1, new object(), 8, true) is null, "A changed session must cancel acceptance.");
gesture.Press(0x09, 1, session, 8);
Require(gesture.Release(0x09, 1, session, 9, true) is null, "Intervening input generation must cancel acceptance.");
gesture.Press(0x09, 1, session, 8);
Require(gesture.Release(0x09, 1, session, 8, false) is null, "Disable, command ownership or lost native focus must cancel acceptance.");
gesture.Press(0x09, 1, session, 8);
gesture.Cancel();
Require(gesture.Release(0x09, 1, session, 8, true) is null, "Dismissal must cancel the pending gesture.");
gesture.Press(0x0D, 1, session, 8);
Require(gesture.Release(0x41, 1, session, 8, true) is null && gesture.IsPending,
    "The last typed letter releasing after Enter down must leave the owned Enter gesture pending.");
Require(gesture.Release(0x0D, 1, session, 8, true) == session && !gesture.IsPending,
    "Letter down, Enter down, letter up, Enter up must accept exactly once.");
Console.WriteLine($"Completion policy checks: {checks}/{checks} passed.");

bool Ready(long now, HotkeyModifiers modifiers = HotkeyModifiers.None) => work.Ready(now, true, false, false, false, modifiers: modifiers);
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}
