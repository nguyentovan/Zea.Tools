using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;
using Zea.Tweakr;

var engine = new SqlCompletionEngine();
var catalog = SqlCatalogSnapshot.Empty with
{
    Relations = [new("dbo", "Customer", false, [new("Id", "int"), new("Name", "text")])]
};
var checks = 0;

var prepared = engine.Prepare(Request("SELECT c.Na|me FROM dbo.Customer c"), catalog);
Require(prepared.TryFilter("Nxme", 2, out _), "The fixture must support cached word edits with a suffix.");
var materialized = Document(prepared.CreateRequest("Nxme", 2));
Require(materialized.TryAdvance(0xBE, ".", HotkeyModifiers.None, 2, out var dotted), "A materialized cached word must accept a dot.");
Require(dotted.Request == Request("SELECT c.Nx.|me FROM dbo.Customer c"), "Structural prediction must preserve cached edits and the original suffix.");

var keyword = engine.Prepare(Request("SELEC| FROM dbo.Customer c"), catalog);
Require(!keyword.TryFilter("SELECT", 6, out _), "Finishing SELECT must leave the ordinary refilter site.");
var select = Advance(Document(keyword.Source), 0x54, "T");
Require(select.Request == Request("SELECT| FROM dbo.Customer c"), "The final keyword letter must be materialized.");
select = Advance(select, 0x20, " ");
Require(engine.Prepare(select.Request, catalog).Initial.Items.Any(i => i.Label == "Name" && i.Edit.NewText == "c.Name"),
    "SELECT followed by a space must prepare columns from the suffix source.");

var from = Advance(Document(Request("SELECT * FROM|")), 0x20, " ");
Require(engine.Prepare(from.Request, catalog).Initial.Items.Any(i => i.Kind == CompletionKind.Table && i.Label == "Customer"),
    "FROM followed by a space must prepare relation proposals.");
var qualified = Advance(Document(Request("SELECT c| FROM dbo.Customer c")), 0xBE, ".");
Require(engine.Prepare(qualified.Request, catalog).Initial.Items.Any(i => i.Label == "Name" && i.Edit.NewText == "Name"),
    "An alias followed by a dot must prepare unqualified column insertion.");
var where = Advance(Document(Request("SELECT * FROM dbo.Customer WHERE|")), 0x20, " ");
var predicate = engine.Prepare(where.Request, catalog).Initial.Items;
Require(predicate.Any(i => i.Label == "Name" && i.Kind == CompletionKind.Column) && predicate.All(i => i.Kind != CompletionKind.Table),
    "WHERE followed by a space must preserve predicate completion semantics.");

var backspace = Advance(Document(Request("SELECT Na|me")), 0x08, null);
Require(backspace.Request == Request("SELECT N|me"), "Backspace must remove exactly one ordinary character.");
var delete = Advance(Document(Request("SELECT Na|me")), 0x2E, null);
Require(delete.Request == Request("SELECT Na|e"), "Delete must preserve the caret while removing the next character.");
Require(Advance(Document(Request("S|")), 0x08, null).Request == Request("|"), "Deleting the first non-indentation character must remain predictable.");
foreach (var key in new[] { 0x08, 0x2E })
    Require(!Document(Request("SELECT Na|me")).TryAdvance(key, null, HotkeyModifiers.Shift, 2, out _), "Shift deletion must fall back instead of predicting a one-character edit.");
var variable = Advance(Document(Request("DECLARE @id int; SELECT |")), 0x32, "@", HotkeyModifiers.Shift);
Require(engine.Prepare(variable.Request, catalog).Initial.Items.Any(i => i.Label == "@id"), "Variable sigils must prepare declared variable proposals.");
var temporary = Advance(Document(Request("CREATE TABLE #items(Id int); SELECT * FROM |")), 0x33, "#", HotkeyModifiers.Shift);
Require(engine.Prepare(temporary.Request, catalog).Initial.Items.Any(i => i.Label == "#items"), "Temporary-table sigils must prepare local relations.");
foreach (var marked in new[] { "  |  x", "abc\r\n|x", "😀|", "\ud83d|\ude00" })
    Require(!Document(Request(marked)).TryAdvance(0x08, null, HotkeyModifiers.None, 2, out _), "Backspace must reject indentation, line joins, and surrogate boundaries.");
foreach (var marked in new[] { "  |  x", "abc|\r\nx", "|😀", "\ud83d|\ude00" })
    Require(!Document(Request(marked)).TryAdvance(0x2E, null, HotkeyModifiers.None, 2, out _), "Delete must reject indentation, line joins, and surrogate boundaries.");
foreach (var text in new[] { "'", "\"", "[", "]", "(", ")", "\r", "\n", "\t", "ab" })
    Require(!Document(Request("SELECT |" )).TryAdvance(0x41, text, HotkeyModifiers.None, 2, out _), "Unrecognized editor edits must fall back to capture.");
foreach (var key in new[] { 0x09, 0x0D, 0x1B, 0x25, 0x27, 0x2D })
    Require(!Document(Request("SELECT |" )).TryAdvance(key, null, HotkeyModifiers.None, 2, out _), "Navigation and command keys must not advance prediction.");
Require(!Document(Request("SELECT |" )).TryAdvance(0x56, null, HotkeyModifiers.Control, 2, out _), "Paste must fall back to capture.");
Require(!Document(Request("SELECT |" )).TryAdvance(0x41, "a", HotkeyModifiers.Alt, 2, out _), "Modified input must fall back to capture.");
Require(!Document(Request("SELECT |" )).TryAdvance(0x41, "a", HotkeyModifiers.Control | HotkeyModifiers.Shift, 2, out _), "Command chords must fall back to capture.");
Require(Advance(Document(Request("SELECT |")), 0x41, "A", HotkeyModifiers.Shift).Request == Request("SELECT A|"), "Shift alone must preserve uppercase prediction.");
var selection = Document(Request("SELECT |"));
selection = selection with { Origin = selection.Origin with { SelectionLength = 1 } };
Require(!selection.TryAdvance(0x41, "a", HotkeyModifiers.None, 2, out _), "A nonempty native selection must reject prediction.");
Require(!Document(new CompletionRequest(new string('a', CompletionPrediction.MaximumTextLength + 1), 1))
    .TryAdvance(0x41, "a", HotkeyModifiers.None, 2, out _), "Oversized scripts must reject prediction.");

var anchor = Advance(Document(Request("SELECT |")), 0x41, "a");
Require(anchor.TryGetFallbackBounds(out var bounds) && bounds == anchor.Origin.CaretBounds, "A short same-line edit may retain the captured anchor.");
Require(!(anchor with { Request = Request("SELECT\n|a") }).TryGetFallbackBounds(out _), "A different line must reject the captured anchor.");

var expected = Snapshot(Request("SELECT Na|"));
var edit = new CompletionEdit(new CompletionSpan(7, 2), "Na", "c.Name", 6);
Require(CompletionPrediction.TrySeedApplied(expected, catalog, edit, CompletionApplyOutcome.Applied, 10, 10, true, out var seed) &&
    seed!.Request == Request("SELECT c.Name|"), "Applied insertion must seed the exact verified post-edit document.");
Require(Advance(seed!, 0x20, " ").Request == Request("SELECT c.Name |"), "The hidden applied seed must support the next structural character.");
Require(!CompletionPrediction.TrySeedApplied(expected, catalog, edit, CompletionApplyOutcome.Stale, 10, 10, true, out _), "A rejected host edit must never seed prediction.");
Require(!CompletionPrediction.TrySeedApplied(expected, catalog, edit, CompletionApplyOutcome.Applied, 10, 11, true, out _), "Input during Apply or hidden preparation must invalidate the seed.");
Require(!CompletionPrediction.TrySeedApplied(expected, catalog, edit, CompletionApplyOutcome.Applied, 10, 10, false, out _), "Focus loss must invalidate the applied seed.");
var longEdit = edit with { NewText = new string('N', 300), CaretInNewText = 300 };
Require(CompletionPrediction.TrySeedApplied(expected, catalog, longEdit, CompletionApplyOutcome.Applied, 10, 10, true, out var longSeed) &&
    !longSeed!.TryGetFallbackBounds(out _), "A long applied insertion must not reset the captured anchor distance.");

await CheckCoalescingAsync();
await CheckGlobalGateAsync();
await CheckDismissAsync();
CheckSelection();
CheckClickAcceptance();
Console.WriteLine($"Completion prediction checks: {checks}/{checks} passed.");

void CheckSelection()
{
    var policy = new CompletionSelectionPolicy();
    var firstSite = engine.Prepare(Request("SELECT |"), catalog);
    var secondSite = engine.Prepare(Request("SELECT |"), catalog);
    var column = Item("BENHNHAN_ID", "b.BENHNHAN_ID", CompletionKind.Column);
    var and = Item("AND", "AND", CompletionKind.Keyword);
    Require(policy.Resolve(firstSite, [column, and]) == 0, "A new site must select its highest-ranked candidate.");
    Require(policy.Resolve(secondSite, [and, column]) == 0, "A new word must select AND instead of retaining the previous column.");
    Require(policy.Resolve(secondSite, [column, and]) == 0, "Automatic refiltering must select the new best candidate in the same site.");
    policy.Choose(and);
    Require(policy.Resolve(secondSite, [column, and]) == 1, "An explicit arrow or pointer choice must survive filtering within the same site.");
    Require(policy.Resolve(firstSite, [column, and]) == 0, "A new site must reset an explicit choice even when the items are identical.");
    policy.Choose(and);
    Require(policy.Resolve(firstSite, [column]) == 0, "Filtering out an explicit choice must return to the highest-ranked item.");
    Require(policy.Resolve(firstSite, [column, and]) == 0, "A filtered-out manual choice must not return when its candidate reappears.");
    policy.Choose(and);
    Require(policy.Resolve(firstSite, []) == -1, "An empty batch must have no selection.");
    Require(policy.Resolve(firstSite, [column, and]) == 0, "An empty batch must clear manual intent before candidates return.");
    var left = Item("Id", "a.Id");
    var right = Item("Id", "b.Id");
    policy.Choose(right);
    Require(policy.Resolve(firstSite, [left, right]) == 1, "Same-label columns with different insertions must have distinct selection identities.");
    var changed = right with { Score = 999, Edit = right.Edit with { Span = new CompletionSpan(50, 3), ExpectedText = "new" } };
    Require(policy.Resolve(firstSite, [left, changed]) == 1, "Scores and replacement ranges must not change candidate identity.");
    foreach (var other in new[]
    {
        right with { Kind = CompletionKind.Alias }, right with { Label = "ID" },
        right with { Detail = "other source" }, right with { FilterText = "OtherId" },
        right with { Edit = right.Edit with { NewText = "c.Id" } }
    })
    {
        policy.Choose(right);
        Require(policy.Resolve(firstSite, [left, other]) == 0, "Every candidate identity field must distinguish a different insertion choice.");
    }
    static CompletionItem Item(string label, string inserted, CompletionKind kind = CompletionKind.Column) =>
        new(label, "source", kind, label, 100, new CompletionEdit(new CompletionSpan(7, 0), "", inserted, inserted.Length));
}

void CheckClickAcceptance()
{
    var policy = new CompletionSelectionPolicy();
    var site = engine.Prepare(Request("SELECT |"), catalog);
    var nextSite = engine.Prepare(Request("SELECT |"), catalog);
    var item = site.Initial.Items[0];
    var other = site.Initial.Items[1];
    policy.Resolve(site, site.Initial.Items);
    var accepted = new List<CompletionItem>();
    Require(policy.Release(item, 0, true, true) is null, "Hover or an unowned release must not accept a candidate.");
    policy.Press(item, 0, true);
    Require(accepted.Count == 0, "One left press must wait for release before insertion.");
    if (policy.Release(item, 0, true, true) is { } first) accepted.Add(first);
    Require(accepted.Count == 1 && ReferenceEquals(accepted[0], item), "One left click must accept the exact pressed candidate on release.");
    Require(policy.Release(item, 0, true, true) is null, "A duplicate release must not insert twice.");
    policy.Press(item, 0, false);
    Require(policy.Release(item, 0, false, true) is null, "A right click must not accept a candidate.");
    policy.Press(item, 0, true);
    Require(policy.Release(item, 0, true, false) is null && policy.Release(item, 0, true, true) is null,
        "Releasing outside the pressed row must cancel the click.");
    policy.Press(item, 0, true);
    Require(policy.Release(other, 1, true, true) is null, "Dragging to another row must not accept either candidate.");
    policy.Press(item, 0, true);
    Require(policy.Release(item, 1, true, true) is null, "A repeated candidate in another row must not accept the pressed row.");
    policy.Press(item, 0, true);
    policy.Resolve(nextSite, site.Initial.Items);
    Require(policy.Release(item, 0, true, true) is null, "A changed prepared site must cancel the pending click.");
    policy.Press(item, 0, true);
    var changed = item with { Edit = item.Edit with { Span = new CompletionSpan(item.Edit.Span.Start + 1, 0) } };
    Require(policy.Release(changed, 0, true, true) is null, "A replacement candidate with a changed edit must not inherit a pending click.");
    policy.Press(item, 0, true);
    policy.CancelClick();
    Require(policy.Release(item, 0, true, true) is null, "Popup invalidation must cancel a pending click before a later release.");
    policy.Press(item, 0, true);
    policy.Press(other, 1, false);
    Require(policy.Release(item, 0, true, true) is null, "Another mouse button must cancel an in-progress left click.");
    policy.Press(item, -1, true);
    Require(policy.Release(item, -1, true, true) is null, "A click outside the result rows must not accept a candidate.");
}

async Task CheckCoalescingAsync()
{
    using var lifetime = new CancellationTokenSource();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var calls = new List<CompletionRequest>();
    var published = new List<CompletionRequest>();
    var generation = 1L;
    var typingTokenWasCancelled = false;
    var worker = new CompletionPreparationWorker<CompletionPrediction>(async (document, token) =>
    {
        calls.Add(document.Request);
        if (document.Generation == 1)
        {
            entered.SetResult();
            await release.Task;
            typingTokenWasCancelled = token.IsCancellationRequested;
        }
        return engine.Prepare(document.Request, catalog, token);
    }, document => document.Generation == Volatile.Read(ref generation),
        (document, _) => published.Add(document.Request), error => throw new Exception("Preparation failed", error), lifetime.Token);
    var first = Document(Request("SELECT |"));
    worker.Request(first);
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var second = Advance(first, 0x4E, "N");
    Volatile.Write(ref generation, 2);
    worker.Request(second);
    var third = Advance(second, 0x41, "a");
    Volatile.Write(ref generation, 3);
    worker.Request(third);
    release.SetResult();
    await worker.Operation.WaitAsync(TimeSpan.FromSeconds(2));
    Require(calls.SequenceEqual(new[] { first.Request, third.Request }), "A blocked prediction must prepare only the active document and latest pending document.");
    Require(published.SequenceEqual(new[] { third.Request }), "Rapid input must preserve every known edit and discard the stale first result.");
    Require(!typingTokenWasCancelled, "New typing must not cancel an active grammar preparation.");
}

async Task CheckGlobalGateAsync()
{
    using var lifetime = new CancellationTokenSource();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var generation = 1L;
    var active = 0;
    var maximum = 0;
    var calls = new List<long>();
    var worker = new CompletionPreparationWorker<CompletionPrediction>(async (document, token) =>
    {
        maximum = Math.Max(maximum, ++active);
        calls.Add(document.Generation);
        try
        {
            if (document.Generation == 1) { entered.SetResult(); await release.Task; }
            return engine.Prepare(document.Request, catalog, token);
        }
        finally { active--; }
    }, document => document.Generation == Volatile.Read(ref generation), (_, _) => { },
        error => throw new Exception("Preparation failed", error), lifetime.Token);
    var first = Document(Request("SELECT |"));
    var captured = worker.PrepareAsync(first, lifetime.Token);
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    using var superseded = new CancellationTokenSource();
    var cancelledCapture = worker.PrepareAsync(first, superseded.Token);
    superseded.Cancel();
    Volatile.Write(ref generation, 2);
    var staleCapture = worker.PrepareAsync(first with { Generation = 2 }, lifetime.Token);
    Volatile.Write(ref generation, 3);
    worker.Request(first with { Generation = 3 });
    release.SetResult();
    await captured.WaitAsync(TimeSpan.FromSeconds(2));
    Require(await cancelledCapture.WaitAsync(TimeSpan.FromSeconds(2)) is null,
        "Ordinary cancellation while waiting for the CPU gate must return without throwing.");
    Require(await staleCapture.WaitAsync(TimeSpan.FromSeconds(2)) is null, "A captured job that becomes stale behind the engine gate must not run.");
    await worker.Operation.WaitAsync(TimeSpan.FromSeconds(2));
    Require(maximum == 1 && calls.SequenceEqual(new[] { 1L, 3L }), "Captured and predicted jobs must share one CPU preparation lane.");
}

async Task CheckDismissAsync()
{
    using var lifetime = new CancellationTokenSource();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var generation = 1L;
    var publications = 0;
    var worker = new CompletionPreparationWorker<CompletionPrediction>(async (document, token) =>
    {
        entered.SetResult();
        await release.Task;
        return engine.Prepare(document.Request, catalog, token);
    }, document => document.Generation == Volatile.Read(ref generation), (_, _) => publications++,
        error => throw new Exception("Preparation failed", error), lifetime.Token);
    worker.Request(Document(Request("SELECT |")));
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Volatile.Write(ref generation, 2);
    worker.ClearPending();
    release.SetResult();
    await worker.Operation.WaitAsync(TimeSpan.FromSeconds(2));
    Require(publications == 0, "Escape, pointer input, or focus invalidation must prevent a late popup reopening.");
}

CompletionPrediction Advance(CompletionPrediction document, int key, string? text, HotkeyModifiers modifiers = HotkeyModifiers.None)
{
    Require(document.TryAdvance(key, text, modifiers, document.Generation + 1, out var next), "Known edit was rejected.");
    return next;
}

CompletionPrediction Document(CompletionRequest request) => new(Snapshot(request), catalog, request, 1);
static SqlEditorSnapshot Snapshot(CompletionRequest request) => new(1, 2, "editor", request.Text, request.CaretOffset,
    request.CaretOffset, 0, request.Dialect, new CaretBounds(10, 20, 1, 18), "fixture");
static CompletionRequest Request(string marked)
{
    var caret = marked.IndexOf('|');
    return new CompletionRequest(marked.Remove(caret, 1), caret);
}
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}
