using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;
using Zea.Tweakr;

if (args is ["--write-query", var destination])
{
    File.WriteAllText(destination, SqlServerSchemaProtocol.Query(Guid.Parse("01234567-89ab-cdef-0123-456789abcdef")));
    Console.WriteLine("Generated fixed metadata query.");
    return;
}
if (args is ["--parse-result", var source, var run])
{
    var parsed = SqlServerSchemaProtocol.Parse(File.ReadAllText(source), Guid.Parse(run));
    Console.WriteLine($"Validated {parsed.Snapshot.Relations.Count} relations, {parsed.Snapshot.Relations.Sum(r => r.Columns.Count)} columns, {parsed.Snapshot.Routines.Count} routines, {parsed.Snapshot.ForeignKeys.Count} foreign keys.");
    return;
}

var checks = 0;
Check(WindowsHotkeys.ClassifyPointerInput(0x0200) == Zea.SqlIntegration.SqlCatalogInputKind.PointerMove,
    "WM_MOUSEMOVE is pointer movement rather than a catalog-canceling button input.");
foreach (var message in new nint[] { 0x020A, 0x020E })
    Check(WindowsHotkeys.ClassifyPointerInput(message) == Zea.SqlIntegration.SqlCatalogInputKind.PointerWheel,
        "Vertical and horizontal wheel messages retain catalog cancellation.");
foreach (var message in new nint[] { 0x0201, 0x0202, 0x0203, 0x0204, 0x0205, 0x0206,
    0x0207, 0x0208, 0x0209, 0x020B, 0x020C, 0x020D, 0x1234 })
    Check(WindowsHotkeys.ClassifyPointerInput(message) == Zea.SqlIntegration.SqlCatalogInputKind.PointerButton,
        "Button and unrecognized pointer messages conservatively retain catalog cancellation.");
var nonce = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
var identity = new SqlCatalogIdentity("tsql", "machine\\INSTANCE", "machine", "INSTANCE", "Catalog", 7,
    "cbe83a87-f924-4d26-a3ab-c94792455eb8", "sql_login", "sql_login", "catalog_user", "dbo", "Latin1_General_100_CS_AS", "[]");
var columns = new[]
{
    new SqlCatalogColumn("Ký tự | \"quoted\"\nline", "nvarchar(max)", false, 1),
    new SqlCatalogColumn("amount", "decimal(28,9)", true, 2),
    new SqlCatalogColumn("time", "datetime2(7)", true, 4)
};
var relations = Enumerable.Range(0, 500).Select(i => new SqlCatalogRelation("dbo", "Table" + i, i % 2 == 0, columns)).ToArray();
var snapshot = new SqlCatalogSnapshot(identity.Database, identity.DefaultSchema, true, relations,
    [new("dbo", "Calculate", true, [new("@p", "[custom].[Money Type]", false, 1)])],
    [new("dbo", "Table1", "dbo", "Table2", [columns[0].Name, "amount"], ["amount", columns[0].Name])],
    ["nvarchar", "[custom].[Money Type]"]);
var json = Payload(nonce, identity, snapshot);
var valid = Frames(json, nonce);
Check(json.Length > 65535 && valid.Split('\n').Length > 1000, "Fixture exceeds a result page and 65,535 characters.");
var result = SqlServerSchemaProtocol.Parse(valid, nonce);
Check(result.Snapshot.Relations.Count == 500 && result.Snapshot.Relations.Sum(r => r.Columns.Count) == 1500,
    "All catalog rows are reconstructed beyond the first result page.");
Check(result.Snapshot.Relations[0].Columns[0].Name == columns[0].Name &&
    result.Snapshot.Relations[0].Columns[1].TypeName == "decimal(28,9)" &&
    result.Snapshot.Relations[0].Columns[2].Ordinal == 4, "Unicode, delimiters, full types, and dropped-column ordinal gaps survive.");
Check(result.Snapshot.ForeignKeys[0].SourceColumns.SequenceEqual(new[] { columns[0].Name, "amount" }) &&
    result.Snapshot.ForeignKeys[0].TargetColumns.SequenceEqual(new[] { "amount", columns[0].Name }), "Composite foreign key pair order survives.");
Check(result.Snapshot.Routines[0].Parameters[0].TypeName == "[custom].[Money Type]", "Routine parameter type retains its schema.");
var largeSnapshot = snapshot with
{
    Relations = Enumerable.Range(0, 6000).Select(i => new SqlCatalogRelation("dbo", "Table" + i, false, columns)).ToArray()
};
var largeJson = Payload(nonce, identity, largeSnapshot);
var largePayloadBytes = Encoding.Unicode.GetByteCount(largeJson);
Check(largePayloadBytes > 2 * 1024 * 1024 && (largePayloadBytes + 63) / 64 > 32768,
    "The large capture fixture exceeds 2 MiB and 32,768 frames.");
var largeResult = SqlServerSchemaProtocol.Parse(Frames(largeJson, nonce), nonce);
Check(largeResult.Snapshot.Relations.Count == 6000 && largeResult.Snapshot.Relations.Sum(r => r.Columns.Count) == 18000 &&
    largeResult.Snapshot.Relations[^1].Columns[0].Name == columns[0].Name,
    "A large framed capture reconstructs every relation, column, and Unicode name.");
var compressedPayload = Compress(Encoding.Unicode.GetBytes(largeJson));
var compressedFrames = TransportFrames(compressedPayload, nonce, "GZIP_UTF16LE");
var compressedResult = SqlServerSchemaProtocol.Parse(compressedFrames, nonce);
Check(largeJson.Contains("Ký tự", StringComparison.Ordinal) &&
    JsonSerializer.Serialize(compressedResult.Snapshot, SqlServerSchemaProtocol.JsonOptions) ==
    JsonSerializer.Serialize(largeResult.Snapshot, SqlServerSchemaProtocol.JsonOptions),
    "A large gzip capture preserves the complete catalog and literal UTF-16 Unicode names.");
var oddGzip = Enumerable.Range(0, 32).Select(padding => Compress(Encoding.Unicode.GetBytes(json + new string(' ', padding))))
    .First(payload => payload.Length % 2 != 0);
Check(SqlServerSchemaProtocol.Parse(TransportFrames(oddGzip, nonce, "GZIP_UTF16LE"), nonce).Snapshot.Relations.Count == 500,
    "An odd gzip transport byte count is valid for an even UTF-16 payload.");
Reject(compressedFrames.Replace("|GZIP_UTF16LE|", "|UNKNOWN|", StringComparison.Ordinal), "Unknown transport codecs are rejected.");
var badGzip = (byte[])compressedPayload.Clone();
badGzip[0] = 0;
Reject(TransportFrames(badGzip, nonce, "GZIP_UTF16LE"), "A bad gzip header with a valid transport digest is rejected.");
badGzip = (byte[])compressedPayload.Clone();
badGzip[^8] ^= 1;
Reject(TransportFrames(badGzip, nonce, "GZIP_UTF16LE"), "A bad gzip CRC with a valid transport digest is rejected.");
for (var removed = 1; removed <= 8; removed++)
    Reject(TransportFrames(compressedPayload[..^removed], nonce, "GZIP_UTF16LE"),
        $"A gzip footer missing {removed} bytes is rejected even with a valid transport digest.");
Reject(TransportFrames(compressedPayload[..(compressedPayload.Length / 2)].Concat(compressedPayload[^8..]).ToArray(), nonce, "GZIP_UTF16LE"),
    "A truncated gzip body with its original footer and a valid transport digest is rejected.");
Reject(TransportFrames(Compress([0, 0, 0]), nonce, "GZIP_UTF16LE"), "An odd decompressed UTF-16 byte count is rejected.");
var maximumPayload = Encoding.Unicode.GetBytes(json.PadRight(SqlServerSchemaProtocol.MaximumPayloadBytes / 2));
Check(SqlServerSchemaProtocol.Parse(TransportFrames(Compress(maximumPayload), nonce, "GZIP_UTF16LE"), nonce).Snapshot.Relations.Count == 500,
    "A gzip payload exactly at the 16 MiB decompressed limit is accepted.");
var oversizedPayload = new byte[maximumPayload.Length + 2];
maximumPayload.CopyTo(oversizedPayload, 0);
var oversizedGzip = Compress(oversizedPayload);
Reject(TransportFrames(oversizedGzip, nonce, "GZIP_UTF16LE"), "A small gzip payload expanding beyond 16 MiB is rejected.",
    "Invalid decompressed schema length.");
BinaryPrimitives.WriteUInt32LittleEndian(oversizedGzip.AsSpan(oversizedGzip.Length - 4), SqlServerSchemaProtocol.MaximumPayloadBytes);
Reject(TransportFrames(oversizedGzip, nonce, "GZIP_UTF16LE"), "A forged gzip size cannot bypass the decompressed limit.");
var oversizedHeader = $"ZEA1|{nonce:N}|H|{SqlServerSchemaProtocol.MaximumPayloadBytes + 2}|{SqlServerSchemaProtocol.MaximumFrames + 1}|UTF16LE|{new string('0', 64)}|END\r\n";
try
{
    SqlServerSchemaProtocol.Parse(oversizedHeader, nonce);
    throw new InvalidOperationException("An oversized schema header was accepted.");
}
catch (InvalidDataException error) when (error.Message == "Invalid schema header.")
{ Check(true, "An oversized payload is rejected at the schema header before reading data frames."); }
Reject(oversizedHeader.Replace("|UTF16LE|", "|GZIP_UTF16LE|", StringComparison.Ordinal), "The compressed transport retains the independent header byte limit.");
var lines = valid.Split('\n');
Reject(string.Join('\n', lines[..^2]), "A missing footer is rejected.");
Reject(string.Join('\n', lines.Where((_, i) => i != 3)), "A missing data frame is rejected.");
Reject(string.Join('\n', lines.Take(4).Concat([lines[3]]).Concat(lines.Skip(4))), "A duplicate data frame is rejected.");
var swapped = (string[])lines.Clone();
(swapped[3], swapped[4]) = (swapped[4], swapped[3]);
Reject(string.Join('\n', swapped), "Reordered data frames are rejected.");
var truncated = (string[])lines.Clone();
truncated[3] = truncated[3][..^6] + "|END";
Reject(string.Join('\n', truncated), "A truncated result cell is rejected.");
Reject(valid.Replace(nonce.ToString("N"), Guid.NewGuid().ToString("N"), StringComparison.Ordinal), "An unrelated run is rejected.");
var corrupted = (string[])lines.Clone();
var fields = corrupted[3].TrimEnd('\r').Split('|');
fields[5] = (fields[5][0] == '0' ? "1" : "0") + fields[5][1..];
corrupted[3] = string.Join('|', fields);
Reject(string.Join('\n', corrupted), "Payload corruption with unchanged totals fails SHA256.");
Reject(valid + lines[3], "An extra frame after the footer is rejected.");
Reject(valid + "Completion time: garbage\r\n", "A malformed completion trailer is rejected.");
Reject(valid + "SELECT * FROM secrets\r\n", "Unexpected nonframe output is rejected.");
var frameCount = (Encoding.Unicode.GetByteCount(json) * 2 + 127) / 128;
var trailer = $"({frameCount + 2} rows affected)\r\n\r\nCompletion time: 2026-11-28T02:42:43.1115323+07:00\r\n";
Check(SqlServerSchemaProtocol.Parse(valid + trailer, nonce).Snapshot.Relations.Count == 500, "Known SSMS completion and row-count trailers are accepted outside the framed payload.");
Reject(valid + trailer + "ZEA1|wrongnonce|F|1|1|bad|END\r\n", "A trailer cannot hide a foreign frame.");
var emptySnapshot = SqlCatalogSnapshot.Empty with { Database = "Catalog", Types = [] };
Check(SqlServerSchemaProtocol.Parse(Frames(Payload(nonce, identity, emptySnapshot), nonce), nonce).Snapshot.Relations.Count == 0,
    "A fully framed empty permission-filtered catalog is valid.");
Check(SqlServerSchemaProtocol.Parse(Frames(Payload(nonce, identity with { DatabaseGuid = "" }, snapshot), nonce), nonce).Identity.DatabaseGuid == "",
    "An unavailable optional database GUID does not block ordinary visible metadata.");
Reject(Frames(Payload(nonce, identity, snapshot).Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal), nonce), "An unsupported payload version is rejected.");
Reject(Frames(Payload(nonce, identity, snapshot).Replace("\"version\":1", "\"version\":1,\"version\":1", StringComparison.Ordinal), nonce), "Duplicate JSON properties are rejected.");
Reject(Frames(Payload(nonce, identity, snapshot with { Relations = [new("dbo", "Bad", false, [new("a", "int", true, 2), new("b", "int", true, 1)])] }), nonce),
    "Unordered schema columns are rejected.");

var query = SqlServerSchemaProtocol.Query(nonce);
new TSql160Parser(true).Parse(new StringReader(query), out var errors);
Check(errors.Count == 0, "The generated fixed SQL batch parses as T-SQL. " + string.Join("; ", errors.Select(e => e.Message)));
Check(query.Length <= 16384 && !query.Contains("__", StringComparison.Ordinal), "The query fits the dedicated bounded insertion contract.");
Check(SqlServerSchemaProtocol.MaximumPayloadBytes == 16 * 1024 * 1024 &&
    SqlServerSchemaProtocol.MaximumFrames == SqlServerSchemaProtocol.MaximumPayloadBytes / 64 &&
    SqlServerSchemaProtocol.MaximumResultCharacters == SqlServerSchemaProtocol.MaximumPayloadBytes * 4 &&
    query.Contains(FormattableString.Invariant($"IF @payloadBytes>{SqlServerSchemaProtocol.MaximumPayloadBytes} THROW"), StringComparison.Ordinal) &&
    query.IndexOf("IF @payloadBytes>", StringComparison.Ordinal) < query.IndexOf("COMPRESS(@payload)", StringComparison.Ordinal) &&
    query.Contains(FormattableString.Invariant($"IF @count>{SqlServerSchemaProtocol.MaximumFrames} THROW"), StringComparison.Ordinal) &&
    query.Contains("HASHBYTES('SHA2_256',@transport)", StringComparison.Ordinal),
    "SQL bounds the uncompressed payload before compression and shares the transport digest and frame limits with the parser.");

Check(EditorConnectionHints.SsmsServer("SQLQuery.sql - host.Catalog (sql_login (17))* - SQLQuery.sql - host.Catalog (sql_login (17))* - Microsoft SQL Server Management Studio", "Catalog") == "host",
    "Duplicated SSMS captions select the complete final connection.");
Check(EditorConnectionHints.SsmsPrincipal("mimic.Catalog (fake (999)).sql - (localdb)\\..Catalog (sql_login (17))*", "Catalog") == "sql_login" &&
    EditorConnectionHints.SsmsServer("mimic.Catalog (fake (999)).sql - (localdb)\\..Catalog (sql_login (17))*", "Catalog") == "(localdb)\\.",
    "Filename text cannot replace the paired server and principal.");
Check(EditorConnectionHints.SsmsServer("SQLQuery.sql - host.Catalog (sql_login)", "Catalog") is null &&
    EditorConnectionHints.SsmsPrincipal("SQLQuery.sql - host.Catalog (sql_login (bad))", "Catalog") is null,
    "Unstructured or malformed connection captions remain unbound.");
Check(EditorConnectionHints.SsmsServer("SQLQuery.sql - fake.Catalog (fake (999)) - saved.sql - host.Other (sql_login (17))* - Microsoft SQL Server Management Studio", "Catalog") is null,
    "A connection-shaped filename segment cannot bind when the terminal connection belongs to another database.");

var chord = new HotkeyChord();
chord.SetEnabled(false, false, false, true);
Check(chord.Handle(0x4B, true, HotkeyModifiers.Control, 12, true, 100).Suppress, "Completion alone enables Ctrl+K.");
chord.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 110);
Check(chord.Handle(0x52, true, HotkeyModifiers.Control, 12, false, 120).Suppress, "Ctrl+K,R consumes the command key.");
Check(chord.Handle(0x52, false, HotkeyModifiers.Control, 12, false, 130).Command == HotkeyCommand.None,
    "Schema refresh waits for modifier release.");
var dispatch = chord.Handle(0x11, false, HotkeyModifiers.None, 12, false, 140);
Check(dispatch.Command == HotkeyCommand.RefreshSchema && dispatch.Editor == 12, "Schema dispatch retains the originating editor.");
var held = new HotkeyChord();
held.SetEnabled(false, false, false, true);
held.Handle(0x4B, true, HotkeyModifiers.Control, 12, true, 100);
held.Handle(0x52, true, HotkeyModifiers.Control, 12, false, 110);
held.Handle(0x52, false, HotkeyModifiers.Control, 12, false, 120);
held.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 130);
Check(held.Handle(0x11, false, HotkeyModifiers.None, 12, false, 140).Command == HotkeyCommand.RefreshSchema,
    "A tool that holds K while pressing R still dispatches after release.");
chord.Handle(0x4B, true, HotkeyModifiers.Control, 12, true, 200);
chord.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 210);
chord.Handle(0x52, true, HotkeyModifiers.Control, 12, false, 220);
Check(chord.Handle(0x11, false, HotkeyModifiers.None, 99, false, 230).Command == HotkeyCommand.None, "A foreground change cancels the pending schema command.");
var disabled = new HotkeyChord();
disabled.SetEnabled(true, true, false, false);
disabled.Handle(0x4B, true, HotkeyModifiers.Control, 12, true, 300);
disabled.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 310);
var disabledRefresh = disabled.Handle(0x52, true, HotkeyModifiers.Control, 12, false, 320);
Check(disabledRefresh.Suppress && disabledRefresh.ReplaySqlPrefix && disabledRefresh.Command == HotkeyCommand.None,
    "A disabled schema refresh returns the prefix and R to the editor.");

foreach (var completionOnly in new[] { false, true })
foreach (var holdK in new[] { false, true })
foreach (var key in new[] { 0x43, 0x55 })
{
    var native = BeginSqlChord(!completionOnly, !completionOnly, true, holdK);
    var tail = native.Handle(key, true, HotkeyModifiers.Control, 12, false, 120);
    Check(tail.Suppress && tail.ReplaySqlPrefix && tail.Editor == 12 && tail.Command == HotkeyCommand.None,
        $"Ctrl+K,{(char)key} returns one ordered native chord to its editor, holdK={holdK}, completionOnly={completionOnly}.");
    var repeat = native.Handle(key, true, HotkeyModifiers.Control, 12, false, 130);
    Check(!repeat.Suppress && !repeat.ReplaySqlPrefix && repeat.Command == HotkeyCommand.None,
        "Repeating a native tail passes through without replaying the prefix again.");
    Check(!native.Handle(key, false, HotkeyModifiers.Control, 12, false, 140).Suppress,
        "A native tail release passes through after its replayed key-down.");
    if (holdK)
        Check(native.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 150).Suppress,
            "The original held K release remains suppressed after native replay.");
    var release = native.Handle(0xA2, false, HotkeyModifiers.None, 12, false, 160);
    Check(!release.Suppress && !release.ReplaySqlPrefix && release.Command == HotkeyCommand.None,
        "Native chord completion leaves no deferred Zea command or second prefix replay.");
}

foreach (var key in new[] { 0x11, 0xA2, 0xA3 })
foreach (var holdK in new[] { false, true })
{
    var split = BeginSqlChord(holdK: holdK);
    var release = split.Handle(key, false, HotkeyModifiers.None, 12, false, 120);
    Check(release.Suppress && release.ReplaySqlPrefix && release.Editor == 12 && release.Command == HotkeyCommand.None,
        "Releasing the last Control replays the prefix before the original Control release.");
    if (holdK)
        Check(split.Handle(0x4B, false, HotkeyModifiers.None, 12, false, 130).Suppress,
            "A held prefix key releases once after split-chord replay.");
    var tail = split.Handle(0x43, true, HotkeyModifiers.Control, 12, false, 140);
    Check(!tail.Suppress && !tail.ReplaySqlPrefix && tail.Command == HotkeyCommand.None,
        "The editor owns Ctrl+C after a split Ctrl+K release.");
}

foreach (var (key, format, convert, completion) in new[]
    { (0x59, false, true, true), (0x47, true, false, true), (0x52, true, true, false) })
{
    var unavailable = BeginSqlChord(format, convert, completion);
    var tail = unavailable.Handle(key, true, HotkeyModifiers.Control, 12, false, 120);
    Check(tail.Suppress && tail.ReplaySqlPrefix && tail.Command == HotkeyCommand.None,
        "A disabled Zea tail returns the complete native chord to the editor.");
}

foreach (var (key, command) in new[]
    { (0x59, HotkeyCommand.FormatSql), (0x47, HotkeyCommand.ConvertLog), (0x52, HotkeyCommand.RefreshSchema) })
foreach (var holdK in new[] { false, true })
{
    var owned = BeginSqlChord(holdK: holdK);
    var tail = owned.Handle(key, true, HotkeyModifiers.Control, 12, false, 120);
    Check(tail.Suppress && !tail.ReplaySqlPrefix && tail.Command == HotkeyCommand.None,
        "An enabled Zea tail stays suppressed without replaying the editor prefix.");
    var tailUp = owned.Handle(key, false, HotkeyModifiers.Control, 12, false, 130);
    Check(tailUp.Suppress && !tailUp.ReplaySqlPrefix && tailUp.Command == HotkeyCommand.None,
        "Zea waits for Control release after its tail key releases.");
    if (holdK) owned.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 140);
    var release = owned.Handle(0xA2, false, HotkeyModifiers.None, 12, false, 150);
    Check(!release.ReplaySqlPrefix && release.Command == command && release.Editor == 12,
        "The enabled Zea command dispatches once with its originating editor.");
}

foreach (var (foreground, now) in new[] { ((nint)99, 120L), ((nint)12, 1700L) })
foreach (var releaseControl in new[] { false, true })
{
    var canceled = BeginSqlChord();
    var resultAfterCancel = canceled.Handle(releaseControl ? 0xA2 : 0x43, !releaseControl,
        releaseControl ? HotkeyModifiers.None : HotkeyModifiers.Control, foreground, false, now);
    Check(!resultAfterCancel.Suppress && !resultAfterCancel.ReplaySqlPrefix && resultAfterCancel.Command == HotkeyCommand.None,
        "A changed editor or expired prefix cancels without replaying into a different context.");
}

foreach (var modifiers in new[] { HotkeyModifiers.Control | HotkeyModifiers.Shift, HotkeyModifiers.Control | HotkeyModifiers.Alt })
{
    var canceled = BeginSqlChord();
    var modifier = canceled.Handle(modifiers.HasFlag(HotkeyModifiers.Shift) ? 0xA0 : 0xA4, true, modifiers, 12, false, 120);
    var tail = canceled.Handle(0x43, true, HotkeyModifiers.Control, 12, false, 130);
    Check(!modifier.ReplaySqlPrefix && !tail.Suppress && !tail.ReplaySqlPrefix,
        "Adding Shift or Alt cancels the pending prefix without replay.");
}

var directory = Path.Combine(Path.GetTempPath(), "zea-schema-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var editor = new SqlEditorSnapshot(1, 10, "tabA", "select 1", 8, 8, 0, "tsql", new(0, 0, 1, 16), "Catalog", ServerHint: "server", PrincipalHint: "sql_login");
    var cache = new SqlEditorCatalogs(directory);
    await cache.WarmAsync();
    var stages = new List<SqlCatalogRefreshStage>();
    var filesAtSaving = -1;
    var beforeBuilding = false;
    var readyAtSaving = false;
    var progress = new ImmediateProgress<SqlCatalogRefreshStage>(stage =>
    {
        stages.Add(stage);
        if (stage == SqlCatalogRefreshStage.BuildingIndex)
            beforeBuilding = cache.GetSnapshot(editor) == null && CompletionCatalogIndex.GetPrepared(result.Snapshot) == null;
        if (stage == SqlCatalogRefreshStage.SavingCache)
        {
            filesAtSaving = Directory.GetFiles(directory, "*.json").Length;
            readyAtSaving = cache.GetSnapshot(editor) == null && CompletionCatalogIndex.GetPrepared(result.Snapshot) != null;
        }
    });
    Check(await cache.SaveAsync(editor, result, CancellationToken.None, progress) is SqlCatalogRefreshOutcome.Saved, "A SQL-authenticated catalog saves without comparing the Windows user.");
    Check(stages.SequenceEqual(new[] { SqlCatalogRefreshStage.BuildingIndex, SqlCatalogRefreshStage.SavingCache }) &&
        beforeBuilding && readyAtSaving && filesAtSaving == 0,
        "The index is built between the building and saving stages, before file or snapshot publication.");
    Check(Directory.GetFiles(directory, "*.json") is [var firstFile] &&
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(firstFile), "^server_Catalog_[a-f0-9]{12}\\.json$"), "One readable server/database file with a collision suffix is created.");
    Check(cache.GetSnapshot(editor with { EditorIdentity = "tabB", Text = "" })?.Relations.Count == 500, "Another tab with matching server, database, and principal reuses the saved catalog.");
    foreach (var dialect in new[] { "TSQL", "sqlserver", "MSSQL", "t-sql" })
        Check(cache.GetSnapshot(editor with { Dialect = dialect })?.Relations.Count == 500, "SQL Server aliases reuse the canonical schema engine.");
    foreach (var dialect in new[] { "mysql", " tsql", "", "postgres" })
        Check(cache.GetSnapshot(editor with { Dialect = dialect }) is null, "Unsupported or different dialects cannot reuse a SQL Server catalog.");
    Check(cache.GetSnapshot(editor with { PrincipalHint = "other_login" }) is null && cache.GetSnapshot(editor with { PrincipalHint = null }) is null,
        "A different or unknown login cannot receive the file's catalog.");
    Check(cache.GetSnapshot(editor with { ServerHint = "other" }) is null && cache.GetSnapshot(editor with { DatabaseHint = "Other" }) is null,
        "A different server or database cannot receive the catalog.");
    var previousSnapshot = cache.GetSnapshot(editor)!;
    var previousIndex = CompletionCatalogIndex.GetPrepared(previousSnapshot);
    var restarted = new SqlEditorCatalogs(directory);
    await restarted.WarmAsync();
    var restored = restarted.GetSnapshot(editor with { EditorIdentity = "after-restart" });
    Check(restored?.Relations.Count == 500 && CompletionCatalogIndex.GetPrepared(restored) is { } restoredIndex &&
        !ReferenceEquals(previousIndex, restoredIndex) && restoredIndex.TryGetOrdinal("Table0", out _),
        "After restart, a matching SSMS tab receives a restored snapshot with its complete index ready.");
    Check(restarted.GetSnapshot(editor with { PrincipalHint = "other_login" }) is null, "Restart does not weaken the principal guard.");
    var file = Directory.GetFiles(directory, "*.json").Single();
    var previous = await File.ReadAllBytesAsync(file);
    var updated = result with { Snapshot = result.Snapshot with { Relations = [], ForeignKeys = [] } };
    using (var cancelled = new CancellationTokenSource())
    {
        var cancelStages = new List<SqlCatalogRefreshStage>();
        var cancelProgress = new ImmediateProgress<SqlCatalogRefreshStage>(stage =>
        {
            cancelStages.Add(stage);
            if (stage == SqlCatalogRefreshStage.BuildingIndex) cancelled.Cancel();
        });
        Check(await cache.SaveAsync(editor, updated, cancelled.Token, cancelProgress)
            is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.Cancelled } &&
            cancelStages.SequenceEqual([SqlCatalogRefreshStage.BuildingIndex]) && CompletionCatalogIndex.GetPrepared(updated.Snapshot) == null,
            "Cancelling at the index stage aborts before saving or publishing the replacement index.");
    }
    var afterCancellation = await File.ReadAllBytesAsync(file);
    Check(previous.SequenceEqual(afterCancellation) && ReferenceEquals(cache.GetSnapshot(editor), previousSnapshot) &&
        ReferenceEquals(CompletionCatalogIndex.GetPrepared(previousSnapshot), previousIndex),
        "Cancellation preserves the last good file, memory catalog, and its index.");
    using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Check(await cache.SaveAsync(editor, updated, CancellationToken.None)
            is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.PersistenceFailed }, "A denied atomic replacement reports persistence failure.");
    }
    var afterFailure = await File.ReadAllBytesAsync(file);
    Check(previous.SequenceEqual(afterFailure) && ReferenceEquals(cache.GetSnapshot(editor), previousSnapshot) &&
        ReferenceEquals(CompletionCatalogIndex.GetPrepared(previousSnapshot), previousIndex),
        "Replacement failure preserves the previous bytes, in-memory catalog, and its index.");
    Check(Directory.GetFiles(directory, "*.tmp").Length == 0, "Failed saves remove only their temporary file.");
    Check(await cache.SaveAsync(editor, updated, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
        Directory.GetFiles(directory, "*.json").Length == 1 && ReferenceEquals(cache.GetSnapshot(editor), updated.Snapshot) &&
        CompletionCatalogIndex.GetPrepared(updated.Snapshot) is { } updatedIndex && !ReferenceEquals(previousIndex, updatedIndex) &&
        !updatedIndex.TryGetOrdinal("Table0", out _),
        "A successful refresh publishes the replacement snapshot and a ready index without the previous table.");
    var otherPrincipal = result with { Identity = result.Identity with { OriginalLogin = "other_login", Login = "other_login", DatabaseUser = "other_user" } };
    Check(await cache.SaveAsync(editor with { PrincipalHint = "other_login" }, otherPrincipal, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
        Directory.GetFiles(directory, "*.json").Length == 1 && cache.GetSnapshot(editor) is null &&
        cache.GetSnapshot(editor with { PrincipalHint = "other_login" })?.Relations.Count == 500,
        "Refreshing the same server/database with another login replaces the single file and updates principal isolation.");
    await File.WriteAllTextAsync(file, "{broken");
    var corrupt = new SqlEditorCatalogs(directory);
    await corrupt.WarmAsync();
    Check(corrupt.GetSnapshot(editor) is null, "A corrupt file is a cache miss.");
    await File.WriteAllTextAsync(file, "{\"version\":1,\"server\":\"server\",\"database\":\"Catalog\",\"catalog\":null,\"sha256\":\"bad\"}");
    var missingCatalog = new SqlEditorCatalogs(directory);
    await missingCatalog.WarmAsync();
    Check(missingCatalog.GetSnapshot(editor) is null && await missingCatalog.SaveAsync(editor, result, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved,
        "A null catalog file cannot fault warming or block a subsequent refresh.");
    await File.WriteAllTextAsync(file, "{\"version\":1,\"server\":\"server\",\"database\":\"Catalog\",\"catalog\":{\"identity\":null,\"snapshot\":null},\"sha256\":\"bad\"}");
    var missingIdentity = new SqlEditorCatalogs(directory);
    await missingIdentity.WarmAsync();
    Check(missingIdentity.GetSnapshot(editor) is null, "A null identity file is a cache miss.");
    Check(SqlEditorCatalogs.FileName("a/b", "c") != SqlEditorCatalogs.FileName("a\\b", "c") &&
        SqlEditorCatalogs.FileName("a_b", "c") != SqlEditorCatalogs.FileName("a", "b_c"), "Filename sanitization and separator ambiguity cannot collide.");
    var lowerCaseIdentity = identity with { Database = "catalog" };
    var lowerCaseCatalog = new SqlVerifiedCatalog(lowerCaseIdentity, snapshot with { Database = "catalog" }, DateTimeOffset.UtcNow);
    Check(await cache.SaveAsync(editor with { DatabaseHint = "catalog" }, lowerCaseCatalog, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
        Directory.GetFiles(directory, "*.json").Length == 2 &&
        !string.Equals(SqlEditorCatalogs.FileName("server", "Catalog"), SqlEditorCatalogs.FileName("server", "catalog"), StringComparison.OrdinalIgnoreCase),
        "Database names that differ only by case remain separate files on Windows.");
    var cacheColumns = Enumerable.Range(1, 8).Select(i =>
        new SqlCatalogColumn("Cột_" + i + "_" + new string('界', 8), "nvarchar(128)", true, i)).ToArray();
    var largeCatalog = result with
    {
        Snapshot = result.Snapshot with
        {
            Relations = Enumerable.Range(0, 9000).Select(i =>
                new SqlCatalogRelation("dbo", "Bảng_" + i + "_" + new string('界', 8), false, cacheColumns)).ToArray(),
            ForeignKeys = []
        }
    };
    Check(JsonSerializer.SerializeToUtf8Bytes(largeCatalog, SqlServerSchemaProtocol.JsonOptions).Length > 8 * 1024 * 1024,
        "The Unicode cache fixture exceeds 8 MiB of UTF-8 JSON.");
    Check(await cache.SaveAsync(editor, largeCatalog, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
        new FileInfo(file).Length > 8 * 1024 * 1024, "A catalog larger than 8 MiB saves completely.");
    var largeRestart = new SqlEditorCatalogs(directory);
    await largeRestart.WarmAsync();
    var warmedLarge = largeRestart.GetSnapshot(editor);
    Check(warmedLarge?.Relations.Count == 9000 && warmedLarge.Relations.Sum(r => r.Columns.Count) == 72000 &&
        warmedLarge.Relations[^1].Name == largeCatalog.Snapshot.Relations[^1].Name &&
        warmedLarge.Relations[^1].Columns[^1].Name == cacheColumns[^1].Name,
        "A catalog larger than 8 MiB reloads every relation, column, and Unicode name after restart.");
}
finally
{
    foreach (var file in Directory.EnumerateFiles(directory)) File.Delete(file);
    Directory.Delete(directory);
}
Console.WriteLine($"Schema protocol, cache, context, SQL syntax, and hotkey checks passed. {checks}/{checks}.");
if (args is ["--compare-protocol"]) CompareProtocol(largeJson, nonce, largeSnapshot);

void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
    Console.WriteLine("PASS " + message);
}

HotkeyChord BeginSqlChord(bool format = true, bool convert = true, bool completion = true, bool holdK = false)
{
    var sequence = new HotkeyChord();
    sequence.SetEnabled(format, convert, false, completion);
    var prefix = sequence.Handle(0x4B, true, HotkeyModifiers.Control, 12, true, 100);
    Check(prefix.Suppress && !prefix.ReplaySqlPrefix && prefix.Command == HotkeyCommand.None,
        "The SQL prefix stays suppressed while Zea waits for a tail.");
    if (!holdK)
        Check(sequence.Handle(0x4B, false, HotkeyModifiers.Control, 12, false, 110).Suppress,
            "The SQL prefix release stays suppressed while Zea waits for a tail.");
    return sequence;
}

void Reject(string text, string message, string? expectedError = null)
{
    try { SqlServerSchemaProtocol.Parse(text, nonce); }
    catch (Exception error) when (error is InvalidDataException or JsonException or FormatException or DecoderFallbackException)
    { Check(expectedError is null || error.Message == expectedError, message); return; }
    throw new InvalidOperationException(message);
}

static string Payload(Guid nonce, SqlCatalogIdentity identity, SqlCatalogSnapshot snapshot) =>
    JsonSerializer.Serialize(new
    {
        version = 1, nonce = nonce.ToString("N"),
        identity = new
        {
            identity.Engine, identity.Server, identity.Machine, identity.Instance, identity.Database, identity.DatabaseId,
            identity.DatabaseGuid, identity.OriginalLogin, identity.Login, identity.DatabaseUser, identity.DefaultSchema,
            identity.Collation, visibility = Array.Empty<object>()
        },
        snapshot = new
        {
            snapshot.Database, snapshot.DefaultSchema, snapshot.CaseSensitive, snapshot.Relations, snapshot.Routines,
            foreignKeys = snapshot.ForeignKeys.Select(fk => new
            {
                fk.SourceSchema, fk.SourceTable, fk.TargetSchema, fk.TargetTable,
                sourceColumns = fk.SourceColumns.Select(name => new { name }), targetColumns = fk.TargetColumns.Select(name => new { name })
            }),
            types = (snapshot.Types ?? []).Select(name => new { name })
        }
    }, new JsonSerializerOptions(SqlServerSchemaProtocol.JsonOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

static string Frames(string json, Guid nonce) => TransportFrames(Encoding.Unicode.GetBytes(json), nonce, "UTF16LE");

static byte[] Compress(byte[] payload)
{
    using var output = new MemoryStream();
    using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(payload);
    return output.ToArray();
}

static string TransportFrames(byte[] bytes, Guid nonce, string codec)
{
    var hex = Convert.ToHexString(bytes);
    var count = (hex.Length + 127) / 128;
    var hash = Convert.ToHexString(SHA256.HashData(bytes));
    var prefix = "ZEA1|" + nonce.ToString("N");
    var text = new StringBuilder("ZeaSchemaFrame\r\n" + new string('-', 200) + "\r\n");
    text.AppendLine($"{prefix}|H|{bytes.Length}|{count}|{codec}|{hash}|END");
    for (var i = 0; i < count; i++) text.AppendLine($"{prefix}|D|{(i + 1).ToString("D6", CultureInfo.InvariantCulture)}|{count.ToString("D6", CultureInfo.InvariantCulture)}|{hex.Substring(i * 128, Math.Min(128, hex.Length - i * 128))}|END");
    text.AppendLine($"{prefix}|F|{bytes.Length}|{count}|{hash}|END");
    return text.ToString();
}

static void CompareProtocol(string json, Guid nonce, SqlCatalogSnapshot expected)
{
    var raw = Encoding.Unicode.GetBytes(json);
    var payloads = new[] { raw, Compress(raw) };
    var codecs = new[] { "UTF16LE", "GZIP_UTF16LE" };
    var texts = payloads.Select((payload, i) => TransportFrames(payload, nonce, codecs[i])).ToArray();
    var expectedJson = JsonSerializer.Serialize(expected, SqlServerSchemaProtocol.JsonOptions);
    var elapsed = new[] { new double[5], new double[5] };
    var successful = 0;
    foreach (var text in texts) Verify(SqlServerSchemaProtocol.Parse(text, nonce));
    for (var run = 0; run < 5; run++)
    for (var side = 0; side < texts.Length; side++)
    {
        var started = Stopwatch.GetTimestamp();
        var parsed = SqlServerSchemaProtocol.Parse(texts[side], nonce);
        elapsed[side][run] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Verify(parsed);
        successful++;
    }
    Console.WriteLine("Local synthetic protocol comparison. Five alternating UTF16LE/GZIP_UTF16LE runs after one warmup each.");
    Console.WriteLine($"Fixture: {expected.Relations.Count} relations, {expected.Relations.Sum(r => r.Columns.Count)} columns. Successful parses: {successful}/10. Logical processors: {Environment.ProcessorCount}.");
    Console.WriteLine("codec,payload_bytes,data_frames,result_characters,parse_median_ms,parse_min_ms,parse_max_ms");
    for (var side = 0; side < texts.Length; side++)
    {
        Array.Sort(elapsed[side]);
        Console.WriteLine(FormattableString.Invariant($"{codecs[side]},{payloads[side].Length},{(payloads[side].Length + 63) / 64},{texts[side].Length},{elapsed[side][2]:F3},{elapsed[side][0]:F3},{elapsed[side][^1]:F3}"));
    }
    Console.WriteLine("Only Parse is timed, including frame validation, SHA256, decompression, JSON, and catalog validation. Complete snapshots are checked outside timing.");
    Console.WriteLine("Serialization, .NET compression, framing, SQL Server, SSMS result reading, network transfer, and cache persistence are outside timing. This does not measure end-to-end capture speed.");

    void Verify(SqlVerifiedCatalog parsed)
    {
        if (JsonSerializer.Serialize(parsed.Snapshot, SqlServerSchemaProtocol.JsonOptions) != expectedJson)
            throw new InvalidOperationException("Protocol comparison returned a different catalog.");
    }
}

sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
