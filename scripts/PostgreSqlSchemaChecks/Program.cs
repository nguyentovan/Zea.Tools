using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;

var nonce = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
if (args is ["--write-query", var destination])
{
    File.WriteAllText(destination, PostgreSqlSchemaProtocol.Query(nonce));
    Console.WriteLine("Wrote the fixed PostgreSQL capture query.");
    return;
}
if (args is ["--parse", var source, var request])
{
    var parsed = PostgreSqlSchemaProtocol.Parse(File.ReadAllText(source), Guid.Parse(request));
    Console.WriteLine(JsonSerializer.Serialize(new { parsed.Identity, parsed.Snapshot.Database,
        Relations = parsed.Snapshot.Relations.Count, Columns = parsed.Snapshot.Relations.Sum(relation => relation.Columns.Count),
        Routines = parsed.Snapshot.Routines.Count, ForeignKeys = parsed.Snapshot.ForeignKeys.Count,
        Types = parsed.Snapshot.Types!.Count, parsed.Snapshot.SearchPath }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    return;
}
if (args.Length != 0) throw new ArgumentException("Use --write-query <path> or --parse <record-path> <nonce>.");

var checkCount = 0;
var fixtureOptions = new JsonSerializerOptions(PostgreSqlSchemaProtocol.JsonOptions)
{
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};
var odd = "Odd ÿ |\n\r\t\u0001 🚀";
var identity = new SqlCatalogIdentity("postgres", "127.0.0.1:5432", "127.0.0.1", "5432", "db ÿ |", 16384, "",
    "signed-in-user", "active-role", "active-role", odd, "en_US.UTF-8",
    "{\"roles\":[\"active-role\"],\"searchPathSetting\":\"Odd ÿ |\",\"searchPath\":[\"pg_catalog\",\"Odd ÿ |\"]}");
var snapshot = new SqlCatalogSnapshot(identity.Database, odd, true,
    [new(odd, "parent ÿ |\n", false, [new("id ÿ |\n", "integer", false, 1), new("other", "numeric(12,3)", true, 3)]),
     new(odd, "child", false, [new("fk1", "integer", true, 1), new("fk2", "numeric(12,3)", true, 4)]),
     new(odd, "view", true, [new("value", "character varying(100)", true, 1)]),
     new(odd, "empty relation", false, [])],
    [new(odd, "overloaded ÿ |\n", true, [new("arg1", "integer", true, 1), new("arg3", "text", true, 3)]),
     new(odd, "overloaded ÿ |\n", true, [new("arg1", "jsonb", true, 1)]),
     new(odd, "no arguments", true, []),
     new(odd, "procedure", false, [new("arg1", "integer", true, 1)])],
    [new(odd, "child", odd, "parent ÿ |\n", ["fk2", "fk1"], ["id ÿ |\n", "other"])],
    ["integer", "numeric", "\"Odd ÿ |\".\"Type ÿ\""], ["pg_catalog", odd]);
var json = Payload(identity, snapshot);
var frame = Frame(Encoding.UTF8.GetBytes(json));
var record = Record(frame, 11);
var result = PostgreSqlSchemaProtocol.Parse(record, nonce);
Check(PostgreSqlSchemaProtocol.HasFooter(record, nonce), "The exact DBeaver record wrapper exposes a complete footer.");
Check(JsonSerializer.Serialize(result.Snapshot, fixtureOptions) == JsonSerializer.Serialize(snapshot, fixtureOptions),
    "Unicode, controls, pipes, exact type names, nullability, ordinal gaps, views, and empty relations survive the transport.");
Check(result.Identity == identity, "The verified identity preserves actual database ID and login context.");
Check(!json.Contains("comparer", StringComparison.Ordinal), "The public snapshot serializes without its derived comparer.");
Check(Encoding.UTF8.GetByteCount(json) > json.Length, "The Unicode fixture distinguishes UTF-8 byte count from character count.");
Check(result.Snapshot.Routines.Count(routine => routine.Name == "overloaded ÿ |\n") == 2,
    "Distinct input type signatures preserve overloaded routine names.");
Check(result.Snapshot.Routines.Single(routine => routine.Name == "no arguments").Parameters.Count == 0,
    "A routine with no input arguments survives.");
Check(result.Snapshot.ForeignKeys[0].SourceColumns.SequenceEqual(new[] { "fk2", "fk1" }) &&
    result.Snapshot.ForeignKeys[0].TargetColumns.SequenceEqual(new[] { "id ÿ |\n", "other" }),
    "Composite foreign key pairs preserve their source and target order.");
Check(PostgreSqlSchemaProtocol.Parse("\n  \n" + Record(frame, 0, "\n") + "   \n", nonce).Identity == identity,
    "Record padding and empty lines do not alter the payload.");
var borderedRecord = string.Join("\r\n", Record(frame, 11).Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
    .Select((line, index) => line + (index == 1 ? "+" : "|"))) + "\r\n";
Check(PostgreSqlSchemaProtocol.Parse(borderedRecord, nonce).Identity == identity && PostgreSqlSchemaProtocol.HasFooter(borderedRecord, nonce),
    "The native DBeaver record's consistent optional trailing field border preserves the complete frame.");
Reject(borderedRecord.Replace("|\r\n", "\r\n", StringComparison.Ordinal),
    "A field border cannot disappear from a bordered header or record.");
Reject(borderedRecord.Replace("+\r\n", "\r\n", StringComparison.Ordinal),
    "A bordered record requires its matching separator border.");
Reject(borderedRecord.Replace(frame, frame + "|", StringComparison.Ordinal),
    "An extra trailing field cannot hide inside the optional record border.");
Check(PostgreSqlSchemaProtocol.Parse(Record(frame.ToUpperInvariant().Replace(nonce.ToString("N").ToUpperInvariant(), nonce.ToString("N"), StringComparison.Ordinal)), nonce).Identity == identity,
    "Uppercase hexadecimal remains valid without changing the nonce.");

var empty = snapshot with { DefaultSchema = "", Relations = [], Routines = [], ForeignKeys = [], Types = [], SearchPath = [] };
Check(PostgreSqlSchemaProtocol.Parse(Record(Frame(Encoding.UTF8.GetBytes(Payload(identity with { DefaultSchema = "" }, empty)))), nonce)
    .Snapshot.Relations.Count == 0, "An empty catalog and empty current schema remain valid.");
var ipv6 = identity with { Machine = "::1", Server = "::1:5432" };
PostgreSqlSchemaProtocol.Validate(ipv6, snapshot);
Check(true, "An IPv6 endpoint follows the same address and port identity contract.");
Invalid(identity with { Machine = "127.0.0.1/32", Server = "127.0.0.1/32:5432" }, snapshot,
    "An inet CIDR rendering cannot replace the query's canonical host address.");
PostgreSqlSchemaProtocol.Validate(identity, snapshot with { Relations = snapshot.Relations.Concat(new[]
{
    new SqlCatalogRelation(odd, "Case", false, []), new SqlCatalogRelation(odd, "case", false, [])
}).ToArray() });
Check(true, "Quoted PostgreSQL names retain case-sensitive identity.");
PostgreSqlSchemaProtocol.Validate(identity, snapshot with { ForeignKeys = snapshot.ForeignKeys.Concat(snapshot.ForeignKeys).ToArray() });
Check(true, "Distinct constraints with identical column pairs fit the existing foreign key model.");

Reject(Record(Change(frame, 1, Guid.NewGuid().ToString("N"))), "A different frame nonce is rejected.");
RejectJson(Mutate(root => root["nonce"] = Guid.NewGuid().ToString("N")), "A different envelope nonce is rejected after a valid digest.");
Reject(Record(Change(frame, 3, new string('0', 64))), "A mismatched digest is rejected.");
Reject(Record(Change(frame, 3, "G" + frame.Split('|')[3][1..])), "A malformed digest is rejected.");
Reject(Record(Change(frame, 4, "G" + frame.Split('|')[4][1..])), "Malformed payload hex is rejected.");
Reject(Record(Change(frame, 4, frame.Split('|')[4][..^1])), "Odd and truncated payload hex is rejected.");
Reject(Record(Change(frame, 2, (Encoding.UTF8.GetByteCount(json) + 1).ToString(CultureInfo.InvariantCulture))),
    "The declared UTF-8 byte count must equal the decoded payload.");
Reject(Record(Change(frame, 2, "0" + Encoding.UTF8.GetByteCount(json).ToString(CultureInfo.InvariantCulture))),
    "The byte count has one canonical decimal spelling.");
Reject(Record(frame[..^4]), "A missing footer is rejected.");
Reject(Record(frame[..^1]), "A partially written footer is rejected.");
Reject(Record(Change(frame, 0, "ZEAPG2")), "An unknown protocol version is rejected.");
Reject(Record(Frame(new byte[] { 0xff, 0xfe })), "Invalid UTF-8 is rejected even when its hash and length match.");
Check(!PostgreSqlSchemaProtocol.HasFooter(Record(frame[..^1]), nonce), "Polling never treats a truncated footer as complete.");
Check(!PostgreSqlSchemaProtocol.HasFooter(Record(Change(frame, 1, Guid.NewGuid().ToString("N"))), nonce),
    "Polling ignores another request's footer.");
Reject(Record("ZEAPG1|" + nonce.ToString("N") + "|ERROR|CatalogTooLarge"), "An oversize error cell cannot pass as a catalog.");
Check(!PostgreSqlSchemaProtocol.HasFooter(Record("ZEAPG1|" + nonce.ToString("N") + "|ERROR|CatalogTooLarge"), nonce),
    "An oversize error cell has no valid footer.");
Reject(Record(Change(frame, 2, (PostgreSqlSchemaProtocol.MaximumPayloadBytes + 1).ToString(CultureInfo.InvariantCulture))),
    "The payload limit is checked before hex decoding.");
Reject(new string(' ', PostgreSqlSchemaProtocol.MaximumResultCharacters + 1), "The complete record text has a hard character limit.");
Reject(frame, "A bare frame without the observed record wrapper is rejected.");
Reject(record.Replace("Row #1", "Row #2", StringComparison.Ordinal), "A different record number is rejected.");
Reject(record.Replace("Row #1", "Row #1|Row #2", StringComparison.Ordinal), "A second result column is rejected.");
Reject(record.Replace("ZeaSchemaPayload|", "OtherSchemaValue|", StringComparison.Ordinal), "Only the exact result column is accepted.");
Reject("unrelated text\n" + record, "Leading unrelated text is rejected.");
Reject(record + "unrelated text\n", "Trailing unrelated text is rejected.");
Reject(record + record, "Duplicate result records are rejected.");
Reject(record.Replace('+', '|'), "A missing field separator is rejected.");
Reject(string.Join('\n', record.Split('\n').Where(line => !line.StartsWith('-'))), "A missing record separator is rejected.");

RejectJson("{" + json[1..].Replace("\"version\":1", "\"version\":1,\"version\":1", StringComparison.Ordinal),
    "Duplicate JSON properties are rejected.");
RejectJson(Mutate(root => root["version"] = 2), "An unknown JSON envelope version is rejected.");
RejectJson(Mutate(root => root["unknown"] = true), "Unknown JSON properties are rejected.");
RejectJson(Mutate(root => root["snapshot"]!.AsObject().Remove("caseSensitive")), "Missing boolean properties do not silently default.");
RejectJson(Mutate(root => root["snapshot"]!["relations"]![0]!["columns"]![0]!.AsObject().Remove("nullable")),
    "Missing column properties do not silently default.");
RejectJson(Mutate(root => root["snapshot"]!["types"] = null), "A null metadata array is rejected.");
RejectJson(Mutate(root => root["snapshot"]!["searchPath"] = null), "A null search path is rejected.");
RejectJson(Mutate(root => root["snapshot"]!["comparer"] = "Ordinal"), "A derived snapshot property is not accepted on the wire.");
RejectJson(Mutate(root => root["identity"]!["databaseId"] = 2147483648L), "An OID outside the shared signed integer model is rejected.");
RejectJson(Mutate(root => root["snapshot"]!["relations"]![0]!["columns"]![0]!["nullable"] = "true"),
    "Incorrect JSON scalar types are rejected.");
RejectJson(json[..^1], "Malformed JSON is rejected after a valid transport digest.");
RejectJson(json + "{}", "A second JSON document is rejected.");
RejectJson(Mutate(root => root["identity"]!["visibility"] = new string('a', 32769)), "Oversize JSON string values are rejected.");
RejectJson(Mutate(root => root["snapshot"]!["types"] = new JsonArray(Enumerable.Range(0, 100001).Select(_ => JsonValue.Create("")).ToArray())),
    "Oversize JSON arrays are rejected.");

Invalid(identity with { Engine = "tsql" }, snapshot, "A catalog from another engine is rejected.");
Invalid(identity with { DatabaseId = 0 }, snapshot, "A missing database OID is rejected.");
Invalid(identity with { DatabaseGuid = Guid.NewGuid().ToString() }, snapshot, "PostgreSQL does not fabricate a database GUID.");
Invalid(identity with { Machine = "" }, snapshot, "A missing server endpoint cannot identify a reusable cache.");
Invalid(identity with { Instance = "65536", Server = "127.0.0.1:65536" }, snapshot, "An invalid endpoint port is rejected.");
Invalid(identity with { Server = "another:5432" }, snapshot, "The server field must match the measured address and port.");
Invalid(identity with { DatabaseUser = "another role" }, snapshot, "The login and database user both identify current_user.");
Invalid(identity, snapshot with { Database = "another" }, "The snapshot database must match its identity.");
Invalid(identity, snapshot with { DefaultSchema = "another" }, "The snapshot schema must match its identity.");
Invalid(identity, snapshot with { CaseSensitive = false }, "PostgreSQL catalog names preserve exact case.");
Invalid(identity, snapshot with { SearchPath = ["pg_catalog"] }, "A nonempty current schema must occur in the effective search path.");
Invalid(identity, snapshot with { Relations = snapshot.Relations.Concat(new[] { snapshot.Relations[0] }).ToArray() },
    "Duplicate relation identities are rejected.");
var badColumns = new SqlCatalogRelation(odd, "bad", false, [new("later", "integer", true, 3), new("earlier", "text", true, 1)]);
Invalid(identity, snapshot with { Relations = [badColumns], ForeignKeys = [] }, "Reversed column ordinals are rejected.");
Invalid(identity, snapshot with { Relations = [badColumns with { Columns = [new("same", "integer", true, 1), new("same", "text", true, 3)] }], ForeignKeys = [] },
    "Duplicate column names are rejected.");
Invalid(identity, snapshot with { Relations = [badColumns with { Columns = [new("zero", "integer", true, 0)] }], ForeignKeys = [] },
    "PostgreSQL column and parameter ordinals start above zero.");
Invalid(identity, snapshot with { Routines = snapshot.Routines.Concat(new[] { snapshot.Routines[0] with
    { Parameters = [new("other name", "integer", true, 2), new("other name 2", "text", true, 5)] } }).ToArray() },
    "A repeated input type signature is rejected even if parameter names and ordinal gaps differ.");
Invalid(identity, snapshot with { ForeignKeys = [snapshot.ForeignKeys[0] with { TargetColumns = ["id ÿ |\n"] }] },
    "A foreign key must contain equal source and target pair counts.");
Invalid(identity, snapshot with { ForeignKeys = [snapshot.ForeignKeys[0] with { TargetTable = "missing" }] },
    "A foreign key target must occur in the visible relations.");
Invalid(identity, snapshot with { ForeignKeys = [snapshot.ForeignKeys[0] with { SourceColumns = ["missing", "fk1"] }] },
    "A foreign key column must occur in its visible relation.");
Invalid(identity, snapshot with { Types = ["integer", "integer"] }, "Duplicate formatted type names are rejected.");
Invalid(identity with { Visibility = "contains\0NUL" }, snapshot, "The cache validator rejects embedded NUL values.");
Invalid(identity, snapshot with { SearchPath = ["pg_catalog", odd, "pg_temp_3"] },
    "A session temporary schema cannot enter the persisted effective search path.");
Invalid(identity, snapshot with { Relations = [snapshot.Relations[0] with { Schema = "pg_temp_3" }], ForeignKeys = [] },
    "A session temporary relation cannot enter the persisted database catalog.");
Invalid(identity, snapshot with { Routines = [snapshot.Routines[0] with { Schema = "pg_temp_3" }] },
    "A session temporary routine cannot enter the persisted database catalog.");
var ordinarySchema = "pgXtempY";
var ordinarySnapshot = snapshot with { DefaultSchema = ordinarySchema,
    Relations = [snapshot.Relations[0] with { Schema = ordinarySchema }], Routines = [], ForeignKeys = [], SearchPath = ["pg_catalog", ordinarySchema] };
PostgreSqlSchemaProtocol.Validate(identity with { DefaultSchema = ordinarySchema }, ordinarySnapshot);
Check(true, "A schema containing similar letters without literal pg_temp_ underscores remains ordinary metadata.");

var longRelations = Enumerable.Range(0, 409).Select(table => new SqlCatalogRelation(odd, "table_" + table, table % 5 == 0,
    Enumerable.Range(1, table < 264 ? 15 : 14).Select(column => new SqlCatalogColumn("column_" + column,
        "character varying(255)", column % 2 == 0, column * 2 - 1)).ToArray())).ToArray();
var longSnapshot = snapshot with { Relations = longRelations, ForeignKeys = [] };
var longJson = Payload(identity, longSnapshot);
var longFrame = Frame(Encoding.UTF8.GetBytes(longJson));
var longRecord = Record(longFrame);
var longResult = PostgreSqlSchemaProtocol.Parse(longRecord, nonce);
Check(longFrame.Length > 65535 && longResult.Snapshot.Relations.Count == 409 &&
    longResult.Snapshot.Relations.Sum(relation => relation.Columns.Count) == 5990,
    "One long result cell preserves all 409 relations and 5990 columns without a row-fetch limit.");
var boundaryJson = json + new string(' ', PostgreSqlSchemaProtocol.MaximumPayloadBytes - Encoding.UTF8.GetByteCount(json));
var boundaryRecord = Record(Frame(Encoding.UTF8.GetBytes(boundaryJson)));
Check(boundaryRecord.Length <= PostgreSqlSchemaProtocol.MaximumResultCharacters &&
    PostgreSqlSchemaProtocol.Parse(boundaryRecord, nonce).Identity == identity,
    "A complete payload at the two MiB byte limit fits the padded record bound and is accepted.");

var query = PostgreSqlSchemaProtocol.Query(nonce);
Check(query.ReplaceLineEndings("\r\n").Length <= 16384,
    "The fixed PostgreSQL query fits the guarded insertion limit with native Windows line endings.");
var secondNonce = Guid.Parse("fedcba98-7654-3210-fedc-ba9876543210");
Check(query.Replace(nonce.ToString("N"), "request", StringComparison.Ordinal) ==
    PostgreSqlSchemaProtocol.Query(secondNonce).Replace(secondNonce.ToString("N"), "request", StringComparison.Ordinal) &&
    !query.Contains("__NONCE__", StringComparison.Ordinal), "The generated query varies only by the canonical GUID nonce.");
Check(query.TrimStart().StartsWith("WITH ", StringComparison.Ordinal) && query.TrimEnd().EndsWith(';') &&
    query.Count(character => character == ';') == 1, "The capture request is one fixed CTE SELECT statement.");

Check(typeof(PostgreSqlSchemaProtocol).Assembly == typeof(SqlEditorCatalogs).Assembly,
    "The protocol checks execute the production integration assembly.");
await PostgreSqlCacheChecks.RunAsync(result, Check);

Console.WriteLine(JsonSerializer.Serialize(new { passed = checkCount, longCellCharacters = longFrame.Length,
    longRecordCharacters = longRecord.Length, longPayloadUtf8Bytes = Encoding.UTF8.GetByteCount(longJson),
    boundaryRecordCharacters = boundaryRecord.Length, maximumPayloadBytes = PostgreSqlSchemaProtocol.MaximumPayloadBytes,
    maximumResultCharacters = PostgreSqlSchemaProtocol.MaximumResultCharacters }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

string Payload(SqlCatalogIdentity context, SqlCatalogSnapshot catalog) =>
    JsonSerializer.Serialize(new FixtureCatalog(1, nonce.ToString("N"), context, catalog), fixtureOptions);

string Frame(byte[] payload) => "ZEAPG1|" + nonce.ToString("N") + "|" + payload.Length.ToString(CultureInfo.InvariantCulture) + "|" +
    Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant() + "|" + Convert.ToHexString(payload).ToLowerInvariant() + "|END";

string Record(string value, int padding = 0, string newline = "\r\n")
{
    var nameWidth = PostgreSqlSchemaProtocol.ColumnName.Length;
    var valueWidth = Math.Max(value.Length + padding, "Row #1".Length);
    return "Name".PadRight(nameWidth) + "|" + "Row #1".PadRight(valueWidth) + newline +
        new string('-', nameWidth) + "+" + new string('-', valueWidth) + newline +
        PostgreSqlSchemaProtocol.ColumnName + "|" + value.PadRight(valueWidth) + newline;
}

string Change(string value, int index, string replacement)
{
    var fields = value.Split('|');
    fields[index] = replacement;
    return string.Join('|', fields);
}

string Mutate(Action<JsonObject> mutation)
{
    var root = JsonNode.Parse(json)!.AsObject();
    mutation(root);
    return root.ToJsonString(fixtureOptions);
}

void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checkCount++;
    Console.WriteLine("PASS " + message);
}

void Reject(string value, string message)
{
    try { PostgreSqlSchemaProtocol.Parse(value, nonce); }
    catch (InvalidDataException) { Check(true, message); return; }
    throw new InvalidOperationException(message);
}

void RejectJson(string value, string message) => Reject(Record(Frame(Encoding.UTF8.GetBytes(value))), message);

void Invalid(SqlCatalogIdentity context, SqlCatalogSnapshot catalog, string message)
{
    try { PostgreSqlSchemaProtocol.Validate(context, catalog); }
    catch (InvalidDataException) { Check(true, message); return; }
    throw new InvalidOperationException(message);
}

sealed record FixtureCatalog(int Version, string Nonce, SqlCatalogIdentity Identity, SqlCatalogSnapshot Snapshot);
