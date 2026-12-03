using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Zea.SqlFormat.Completion;

[assembly: InternalsVisibleTo("CompletionSchemaChecks")]

namespace Zea.SqlIntegration.Completion;

internal static class SqlServerSchemaProtocol
{
    internal const int MaximumPayloadBytes = 16 * 1024 * 1024;
    internal const int MaximumFrames = MaximumPayloadBytes / 64;
    internal const int MaximumResultCharacters = MaximumPayloadBytes * 4;
    internal const string ColumnName = "ZeaSchemaFrame";
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { info =>
            {
                if (info.Type == typeof(SqlCatalogSnapshot))
                    foreach (var property in info.Properties.Where(p => p.Name == "comparer").ToArray()) info.Properties.Remove(property);
            } }
        }
    };

    internal static string Query(Guid nonce) => QueryTemplate
        .Replace("__NONCE__", nonce.ToString("N"), StringComparison.Ordinal)
        .Replace("__MAXIMUM_PAYLOAD_BYTES__", MaximumPayloadBytes.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("__MAXIMUM_FRAMES__", MaximumFrames.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    internal static bool HasFooter(string text, Guid nonce) =>
        text.Contains("ZEA1|" + nonce.ToString("N") + "|F|", StringComparison.Ordinal);

    internal static SqlVerifiedCatalog Parse(string text, Guid nonce)
    {
        if (text.Length > MaximumResultCharacters) throw new InvalidDataException("Schema result exceeds the limit.");
        var prefix = "ZEA1|" + nonce.ToString("N") + "|";
        string[]? header = null;
        var hex = new StringBuilder();
        var next = 1;
        var count = 0;
        var bytes = 0;
        var footer = false;
        var columnSeen = false;
        var separatorSeen = false;
        var completionSeen = false;
        var rowCountSeen = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ');
            if (line.Length == 0) continue;
            if (footer && !completionSeen && line.StartsWith("Completion time: ", StringComparison.Ordinal) &&
                DateTimeOffset.TryParse(line[17..], CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            { completionSeen = true; continue; }
            if (footer && !rowCountSeen && !completionSeen && line.StartsWith('(') && line.EndsWith(" rows affected)", StringComparison.Ordinal) &&
                Number(line[1..^15], out var affected) && affected == count + 2)
            { rowCountSeen = true; continue; }
            if (header is null && line == ColumnName && !columnSeen) { columnSeen = true; continue; }
            if (header is null && columnSeen && !separatorSeen && line.Length <= 200 && line.All(c => c == '-'))
            { separatorSeen = true; continue; }
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || footer || line.Length > 200)
                throw new InvalidDataException("Unexpected schema result line.");
            var fields = line.Split('|');
            if (fields[^1] != "END") throw new InvalidDataException("Truncated schema frame.");
            if (fields[2] == "H")
            {
                if (header is not null || fields.Length != 8 || fields[5] is not ("UTF16LE" or "GZIP_UTF16LE") || fields[6].Length != 64 ||
                    !fields[6].All(IsHex) || !Number(fields[3], out bytes) || bytes < 2 || bytes > MaximumPayloadBytes ||
                    fields[5] == "UTF16LE" && bytes % 2 != 0 ||
                    !Number(fields[4], out count) || count < 1 || count > MaximumFrames || count != (bytes * 2 + 127) / 128)
                    throw new InvalidDataException("Invalid schema header.");
                header = fields;
            }
            else if (fields[2] == "D")
            {
                if (header is null || fields.Length != 7 || fields[3] != next.ToString("D6", CultureInfo.InvariantCulture) ||
                    fields[4] != count.ToString("D6", CultureInfo.InvariantCulture) || next > count ||
                    fields[5].Length != (next == count ? bytes * 2 - (count - 1) * 128 : 128) || !fields[5].All(IsHex))
                    throw new InvalidDataException("Missing, duplicated, or truncated schema frame.");
                hex.Append(fields[5]);
                next++;
            }
            else if (fields[2] == "F")
            {
                if (header is null || fields.Length != 7 || next != count + 1 || fields[3] != header[3] ||
                    fields[4] != header[4] || fields[5] != header[6])
                    throw new InvalidDataException("Incomplete schema footer.");
                footer = true;
            }
            else throw new InvalidDataException("Unknown schema frame.");
        }
        if (header is null || !footer || hex.Length != bytes * 2) throw new InvalidDataException("Incomplete schema result.");
        var payload = Convert.FromHexString(hex.ToString());
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), Convert.FromHexString(header[6])))
            throw new InvalidDataException("Schema digest does not match.");
        if (header[5] == "GZIP_UTF16LE") payload = Decompress(payload);
        var json = Utf16.GetString(payload);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        ValidateJson(document.RootElement);
        var envelope = JsonSerializer.Deserialize<WireCatalog>(json, JsonOptions)
            ?? throw new InvalidDataException("Missing schema payload.");
        if (envelope.Version != 1 || envelope.Nonce != nonce.ToString("N")) throw new InvalidDataException("Wrong schema request.");
        var wire = envelope.Snapshot ?? throw new InvalidDataException("Missing schema snapshot.");
        var context = envelope.Identity ?? throw new InvalidDataException("Missing schema identity.");
        if (context.Visibility?.Any(role => role is null || !Name(role.Name)) == true)
            throw new InvalidDataException("Invalid schema visibility context.");
        var identity = new SqlCatalogIdentity(context.Engine, context.Server, context.Machine, context.Instance,
            context.Database, context.DatabaseId, context.DatabaseGuid, context.OriginalLogin, context.Login,
            context.DatabaseUser, context.DefaultSchema, context.Collation,
            JsonSerializer.Serialize((context.Visibility ?? []).Select(role => role.Name), JsonOptions));
        var foreignKeys = wire.ForeignKeys ?? [];
        var types = wire.Types ?? [];
        if (foreignKeys.Any(fk => fk is null ||
            fk.SourceColumns is null || fk.TargetColumns is null || fk.SourceColumns.Any(c => c is null) ||
            fk.TargetColumns.Any(c => c is null)) || types.Any(t => t is null))
            throw new InvalidDataException("Missing schema metadata.");
        var relations = (wire.Relations ?? []).Select(relation => relation is null
            ? throw new InvalidDataException("Invalid schema relation.") : relation with { Columns = relation.Columns ?? [] }).ToArray();
        var routines = (wire.Routines ?? []).Select(routine => routine is null
            ? throw new InvalidDataException("Invalid schema routine.") : routine with { Parameters = routine.Parameters ?? [] }).ToArray();
        var snapshot = new SqlCatalogSnapshot(wire.Database, wire.DefaultSchema, wire.CaseSensitive, relations,
            routines, foreignKeys.Select(fk => new SqlCatalogForeignKey(fk.SourceSchema, fk.SourceTable,
                fk.TargetSchema, fk.TargetTable, fk.SourceColumns.Select(c => c.Name).ToArray(),
                fk.TargetColumns.Select(c => c.Name).ToArray())).ToArray(), types.Select(t => t.Name).ToArray());
        Validate(identity, snapshot);
        return new(identity, snapshot, DateTimeOffset.UtcNow);
    }

    private static byte[] Decompress(byte[] payload)
    {
        if (payload.Length < 18 || payload[0] != 0x1F || payload[1] != 0x8B || payload[2] != 8)
            throw new InvalidDataException("Invalid compressed schema payload.");
        var bytes = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(payload.Length - 4));
        if (bytes < 2 || bytes > MaximumPayloadBytes || bytes % 2 != 0)
            throw new InvalidDataException("Invalid decompressed schema length.");
        var decoded = new byte[bytes];
        using var input = new MemoryStream(payload, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        var position = 0;
        while (position < decoded.Length)
        {
            var read = gzip.Read(decoded.AsSpan(position));
            if (read == 0) throw new InvalidDataException("Incomplete compressed schema payload.");
            position += read;
        }
        if (gzip.ReadByte() != -1) throw new InvalidDataException("Invalid decompressed schema length.");
        return decoded;
    }

    internal static void Validate(SqlCatalogIdentity identity, SqlCatalogSnapshot snapshot)
    {
        if (identity is null || snapshot is null || identity.Engine != "tsql" || identity.DatabaseId <= 0 ||
            identity.DatabaseGuid is null || identity.DatabaseGuid.Length != 0 && !Guid.TryParse(identity.DatabaseGuid, out _) ||
            new[] { identity.Server, identity.Machine, identity.Database, identity.OriginalLogin, identity.Login,
                identity.DatabaseUser, identity.DefaultSchema, identity.Collation, identity.Visibility }.Any(string.IsNullOrWhiteSpace) ||
            identity.Instance is null || snapshot.Database != identity.Database || snapshot.DefaultSchema != identity.DefaultSchema ||
            snapshot.Relations is null || snapshot.Routines is null || snapshot.ForeignKeys is null || snapshot.Types is null ||
            snapshot.Relations.Count + snapshot.Routines.Count + snapshot.ForeignKeys.Count + snapshot.Types.Count > 100000)
            throw new InvalidDataException("Invalid schema identity or snapshot.");
        var relations = new HashSet<(string, string)>();
        foreach (var relation in snapshot.Relations)
        {
            if (relation is null || !Name(relation.Schema) || !Name(relation.Name) || !relations.Add((relation.Schema, relation.Name)))
                throw new InvalidDataException("Invalid schema relation.");
            ValidateColumns(relation.Columns, false);
        }
        var routines = new HashSet<(string, string)>();
        foreach (var routine in snapshot.Routines)
        {
            if (routine is null || !Name(routine.Schema) || !Name(routine.Name) || !routines.Add((routine.Schema, routine.Name)))
                throw new InvalidDataException("Invalid schema routine.");
            ValidateColumns(routine.Parameters, true);
        }
        foreach (var foreignKey in snapshot.ForeignKeys)
        {
            if (foreignKey is null || !Name(foreignKey.SourceSchema) || !Name(foreignKey.SourceTable) ||
                !Name(foreignKey.TargetSchema) || !Name(foreignKey.TargetTable) || foreignKey.SourceColumns is null ||
                foreignKey.TargetColumns is null || foreignKey.SourceColumns.Count == 0 ||
                foreignKey.SourceColumns.Count != foreignKey.TargetColumns.Count || foreignKey.SourceColumns.Count > 1024 ||
                foreignKey.SourceColumns.Any(c => !Name(c)) || foreignKey.TargetColumns.Any(c => !Name(c)))
                throw new InvalidDataException("Invalid schema foreign key.");
        }
        if (snapshot.Types.Any(type => !Name(type))) throw new InvalidDataException("Invalid schema type.");
    }

    private static void ValidateColumns(IReadOnlyList<SqlCatalogColumn> columns, bool parameters)
    {
        if (columns is null || columns.Count > 32768) throw new InvalidDataException("Invalid schema columns.");
        var previous = parameters ? -1 : 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (column is null || !Name(column.Name) || !Name(column.TypeName) || column.Ordinal <= previous ||
                !names.Add(column.Name)) throw new InvalidDataException("Invalid schema column order.");
            previous = column.Ordinal;
        }
    }

    private static bool Name(string value) => !string.IsNullOrEmpty(value) && value.Length <= 32768 && !value.Contains('\0');
    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'A' and <= 'F';
    private static bool Number(string value, out int number) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);

    private static void ValidateJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate schema property.");
                ValidateJson(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > 100000) throw new InvalidDataException("Schema array exceeds the limit.");
            foreach (var item in element.EnumerateArray()) ValidateJson(item);
        }
        else if (element.ValueKind == JsonValueKind.String && element.GetString() is { } value &&
            (value.Length > 32768 || value.Contains('\0'))) throw new InvalidDataException("Schema string exceeds the limit.");
    }

    private sealed record WireCatalog(int Version, string Nonce, WireIdentity Identity, WireSnapshot Snapshot);
    private sealed record WireIdentity(string Engine, string Server, string Machine, string Instance,
        string Database, int DatabaseId, string DatabaseGuid, string OriginalLogin, string Login,
        string DatabaseUser, string DefaultSchema, string Collation, IReadOnlyList<NamedValue> Visibility);
    private sealed record WireSnapshot(string Database, string DefaultSchema, bool CaseSensitive,
        IReadOnlyList<SqlCatalogRelation> Relations, IReadOnlyList<SqlCatalogRoutine> Routines,
        IReadOnlyList<WireForeignKey> ForeignKeys, IReadOnlyList<NamedValue> Types);
    private sealed record WireForeignKey(string SourceSchema, string SourceTable, string TargetSchema, string TargetTable,
        IReadOnlyList<NamedValue> SourceColumns, IReadOnlyList<NamedValue> TargetColumns);
    private sealed record NamedValue(string Name);

    private const string QueryTemplate = """
        SET NOCOUNT ON;
        DECLARE @nonce varchar(32) = '__NONCE__';
        DECLARE @payload nvarchar(max) = (
        SELECT 1 AS version, @nonce AS nonce,
          JSON_QUERY((SELECT N'tsql' AS engine, CONVERT(nvarchar(256),SERVERPROPERTY('ServerName')) AS server,
            CONVERT(nvarchar(256),SERVERPROPERTY('MachineName')) AS machine,
            COALESCE(CONVERT(nvarchar(256),SERVERPROPERTY('InstanceName')),N'') AS instance,
            DB_NAME() AS [database], DB_ID() AS databaseId,
            COALESCE(CONVERT(nvarchar(36),(SELECT service_broker_guid FROM sys.databases WHERE database_id=DB_ID())),N'') AS databaseGuid,
            ORIGINAL_LOGIN() AS originalLogin, SUSER_SNAME() AS login, USER_NAME() AS databaseUser,
            COALESCE(SCHEMA_NAME(),N'dbo') AS defaultSchema,
            CONVERT(nvarchar(128),DATABASEPROPERTYEX(DB_NAME(),'Collation')) AS collation,
            JSON_QUERY(COALESCE((SELECT r.name FROM sys.database_principals r WHERE r.type='R' AND IS_ROLEMEMBER(r.name)=1
               ORDER BY r.name FOR JSON PATH),N'[]')) AS visibility
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS [identity],
          JSON_QUERY((SELECT DB_NAME() AS [database], COALESCE(SCHEMA_NAME(),N'dbo') AS defaultSchema,
            CAST(CASE WHEN CONVERT(int,COLLATIONPROPERTY(CONVERT(sysname,DATABASEPROPERTYEX(DB_NAME(),'Collation')),
              'ComparisonStyle')) & 1=0 THEN 1 ELSE 0 END AS bit) AS caseSensitive,
            JSON_QUERY(COALESCE((SELECT s.name AS [schema],o.name,CAST(CASE WHEN o.type='V' THEN 1 ELSE 0 END AS bit) AS isView,
              JSON_QUERY(COALESCE((SELECT c.name,
                CASE WHEN t.is_user_defined=1 THEN QUOTENAME(ts.name)+N'.'+QUOTENAME(t.name)
                 WHEN t.name IN ('varchar','char','binary','varbinary') THEN t.name+N'('+CASE WHEN c.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),c.max_length) END+N')'
                 WHEN t.name IN ('nvarchar','nchar') THEN t.name+N'('+CASE WHEN c.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),c.max_length/2) END+N')'
                 WHEN t.name IN ('decimal','numeric') THEN t.name+N'('+CONVERT(nvarchar(10),c.precision)+N','+CONVERT(nvarchar(10),c.scale)+N')'
                 WHEN t.name IN ('time','datetime2','datetimeoffset') THEN t.name+N'('+CONVERT(nvarchar(10),c.scale)+N')'
                 WHEN t.name='float' THEN t.name+N'('+CONVERT(nvarchar(10),c.precision)+N')' ELSE t.name END AS typeName,
                c.is_nullable AS nullable,c.column_id AS ordinal
                FROM sys.columns c JOIN sys.types t ON t.user_type_id=c.user_type_id JOIN sys.schemas ts ON ts.schema_id=t.schema_id
                WHERE c.object_id=o.object_id ORDER BY c.column_id FOR JSON PATH),N'[]')) AS columns
              FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
              WHERE o.type IN ('U','V') AND o.is_ms_shipped=0 ORDER BY s.name,o.name FOR JSON PATH),N'[]')) AS relations,
            JSON_QUERY(COALESCE((SELECT s.name AS [schema],o.name,CAST(CASE WHEN o.type IN ('FN','IF','TF','FS','FT') THEN 1 ELSE 0 END AS bit) AS isFunction,
              JSON_QUERY(COALESCE((SELECT p.name,
                CASE WHEN t.is_user_defined=1 THEN QUOTENAME(ts.name)+N'.'+QUOTENAME(t.name)
                 WHEN t.name IN ('varchar','char','binary','varbinary') THEN t.name+N'('+CASE WHEN p.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),p.max_length) END+N')'
                 WHEN t.name IN ('nvarchar','nchar') THEN t.name+N'('+CASE WHEN p.max_length=-1 THEN N'max' ELSE CONVERT(nvarchar(10),p.max_length/2) END+N')'
                 WHEN t.name IN ('decimal','numeric') THEN t.name+N'('+CONVERT(nvarchar(10),p.precision)+N','+CONVERT(nvarchar(10),p.scale)+N')'
                 WHEN t.name IN ('time','datetime2','datetimeoffset') THEN t.name+N'('+CONVERT(nvarchar(10),p.scale)+N')'
                 WHEN t.name='float' THEN t.name+N'('+CONVERT(nvarchar(10),p.precision)+N')' ELSE t.name END AS typeName,
                p.is_nullable AS nullable,p.parameter_id AS ordinal
                FROM sys.parameters p JOIN sys.types t ON t.user_type_id=p.user_type_id JOIN sys.schemas ts ON ts.schema_id=t.schema_id
                WHERE p.object_id=o.object_id AND p.parameter_id>0 ORDER BY p.parameter_id FOR JSON PATH),N'[]')) AS parameters
              FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
              WHERE o.type IN ('P','PC','FN','IF','TF','FS','FT') AND o.is_ms_shipped=0 ORDER BY s.name,o.name FOR JSON PATH),N'[]')) AS routines,
            JSON_QUERY(COALESCE((SELECT ss.name AS sourceSchema,so.name AS sourceTable,ts.name AS targetSchema,tt.name AS targetTable,
              JSON_QUERY((SELECT sc.name AS name FROM sys.foreign_key_columns fkc JOIN sys.columns sc
                ON sc.object_id=fkc.parent_object_id AND sc.column_id=fkc.parent_column_id WHERE fkc.constraint_object_id=fk.object_id
                ORDER BY fkc.constraint_column_id FOR JSON PATH)) AS sourceColumns,
              JSON_QUERY((SELECT tc.name AS name FROM sys.foreign_key_columns fkc JOIN sys.columns tc
                ON tc.object_id=fkc.referenced_object_id AND tc.column_id=fkc.referenced_column_id WHERE fkc.constraint_object_id=fk.object_id
                ORDER BY fkc.constraint_column_id FOR JSON PATH)) AS targetColumns
              FROM sys.foreign_keys fk JOIN sys.objects so ON so.object_id=fk.parent_object_id JOIN sys.schemas ss ON ss.schema_id=so.schema_id
              JOIN sys.objects tt ON tt.object_id=fk.referenced_object_id JOIN sys.schemas ts ON ts.schema_id=tt.schema_id
              ORDER BY fk.object_id FOR JSON PATH),N'[]')) AS foreignKeys,
            JSON_QUERY(COALESCE((SELECT CASE WHEN t.is_user_defined=1 THEN QUOTENAME(s.name)+N'.'+QUOTENAME(t.name) ELSE t.name END AS name
              FROM sys.types t JOIN sys.schemas s ON s.schema_id=t.schema_id ORDER BY s.name,t.name FOR JSON PATH),N'[]')) AS types
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS snapshot
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        DECLARE @payloadBytes int=DATALENGTH(@payload);
        IF @payloadBytes>__MAXIMUM_PAYLOAD_BYTES__ THROW 50000,'Zea schema exceeds the capture limit.',1;
        DECLARE @transport varbinary(max)=COMPRESS(@payload), @codec varchar(12)='GZIP_UTF16LE';
        IF DATALENGTH(@transport)>=@payloadBytes
        BEGIN
          SET @transport=CONVERT(varbinary(max),@payload);
          SET @codec='UTF16LE';
        END;
        DECLARE @bytes int=DATALENGTH(@transport), @hex varchar(max)=CONVERT(varchar(max),@transport,2);
        DECLARE @count int=(LEN(@hex)+127)/128, @hash varchar(64)=CONVERT(varchar(64),HASHBYTES('SHA2_256',@transport),2);
        IF @count>__MAXIMUM_FRAMES__ THROW 50000,'Zea schema exceeds the capture limit.',1;
        ;WITH digits AS (SELECT i FROM (VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) AS d(i)),
        n AS (SELECT TOP (@count) ROW_NUMBER() OVER (ORDER BY a.i,b.i,c.i,d.i,e.i,f.i) AS i
          FROM digits a CROSS JOIN digits b CROSS JOIN digits c CROSS JOIN digits d CROSS JOIN digits e CROSS JOIN digits f
          ORDER BY a.i,b.i,c.i,d.i,e.i,f.i), frames AS (
          SELECT 0 AS ordering,CONVERT(nvarchar(200),'ZEA1|'+@nonce+'|H|'+CONVERT(varchar(10),@bytes)+'|'+CONVERT(varchar(10),@count)+'|'+@codec+'|'+@hash+'|END') AS frame
          UNION ALL SELECT i,CONVERT(nvarchar(200),'ZEA1|'+@nonce+'|D|'+RIGHT('000000'+CONVERT(varchar(6),i),6)+'|'+RIGHT('000000'+CONVERT(varchar(6),@count),6)+'|'+SUBSTRING(@hex,(i-1)*128+1,128)+'|END') FROM n
          UNION ALL SELECT @count+1,CONVERT(nvarchar(200),'ZEA1|'+@nonce+'|F|'+CONVERT(varchar(10),@bytes)+'|'+CONVERT(varchar(10),@count)+'|'+@hash+'|END'))
        SELECT frame AS ZeaSchemaFrame FROM frames ORDER BY ordering;
        """;
}
