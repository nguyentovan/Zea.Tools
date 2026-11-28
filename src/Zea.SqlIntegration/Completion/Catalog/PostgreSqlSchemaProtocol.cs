using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zea.SqlFormat.Completion;

[assembly: InternalsVisibleTo("PostgreSqlSchemaChecks")]

namespace Zea.SqlIntegration.Completion;

internal static class PostgreSqlSchemaProtocol
{
    internal const int MaximumPayloadBytes = 2 * 1024 * 1024;
    internal const int MaximumResultCharacters = 16 * 1024 * 1024;
    internal const string ColumnName = "ZeaSchemaPayload";
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };

    internal static string Query(Guid nonce) => QueryTemplate.Replace("__NONCE__", nonce.ToString("N"), StringComparison.Ordinal);

    internal static bool HasFooter(string text, Guid nonce)
    {
        try
        {
            var frame = ExtractFrame(text);
            return frame.StartsWith("ZEAPG1|" + nonce.ToString("N") + "|", StringComparison.Ordinal) &&
                frame.EndsWith("|END", StringComparison.Ordinal);
        }
        catch (InvalidDataException) { return false; }
    }

    internal static SqlVerifiedCatalog Parse(string text, Guid nonce)
    {
        var fields = ExtractFrame(text).Split('|');
        if (fields.Length != 6 || fields[0] != "ZEAPG1" || fields[1] != nonce.ToString("N") || fields[5] != "END" ||
            !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var byteCount) ||
            byteCount < 2 || byteCount > MaximumPayloadBytes || fields[2] != byteCount.ToString(CultureInfo.InvariantCulture) ||
            fields[3].Length != 64 || !fields[3].All(IsHex) || fields[4].Length != byteCount * 2 || !fields[4].All(IsHex))
            throw new InvalidDataException("Invalid or incomplete PostgreSQL schema frame.");

        var payload = Convert.FromHexString(fields[4]);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), Convert.FromHexString(fields[3])))
            throw new InvalidDataException("PostgreSQL schema digest does not match.");

        string json;
        try { json = Utf8.GetString(payload); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("PostgreSQL schema payload is not valid UTF-8.", ex); }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            ValidateJson(document.RootElement);
            ValidateShape(document.RootElement);
            var envelope = JsonSerializer.Deserialize<WireCatalog>(json, JsonOptions)
                ?? throw new InvalidDataException("Missing PostgreSQL schema payload.");
            if (envelope.Version != 1 || envelope.Nonce != nonce.ToString("N"))
                throw new InvalidDataException("Wrong PostgreSQL schema request.");
            Validate(envelope.Identity, envelope.Snapshot);
            return new(envelope.Identity, envelope.Snapshot, DateTimeOffset.UtcNow);
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid PostgreSQL schema JSON.", ex); }
    }

    internal static void Validate(SqlCatalogIdentity identity, SqlCatalogSnapshot snapshot)
    {
        if (identity is null || snapshot is null || identity.Engine != "postgres" || identity.DatabaseId <= 0 ||
            identity.DatabaseGuid != "" || !IPAddress.TryParse(identity.Machine, out _) ||
            !int.TryParse(identity.Instance, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535 || identity.Instance != port.ToString(CultureInfo.InvariantCulture) ||
            identity.Server != identity.Machine + ":" + identity.Instance ||
            new[] { identity.Database, identity.OriginalLogin, identity.Login, identity.DatabaseUser,
                identity.Collation, identity.Visibility }.Any(value => !Name(value)) ||
            identity.Login != identity.DatabaseUser ||
            !Text(identity.DefaultSchema) || snapshot.Database != identity.Database ||
            snapshot.DefaultSchema != identity.DefaultSchema || !snapshot.CaseSensitive ||
            snapshot.Relations is null || snapshot.Routines is null || snapshot.ForeignKeys is null ||
            snapshot.Types is null || snapshot.SearchPath is null ||
            (long)snapshot.Relations.Count + snapshot.Routines.Count + snapshot.ForeignKeys.Count + snapshot.Types.Count > 100000 ||
            snapshot.SearchPath.Count > 100000 || snapshot.SearchPath.Any(value => !Name(value)) ||
            snapshot.SearchPath.Any(value => !PersistentSchema(value)) ||
            identity.DefaultSchema.Length != 0 && !snapshot.SearchPath.Contains(identity.DefaultSchema, StringComparer.Ordinal))
            throw new InvalidDataException("Invalid PostgreSQL schema identity or snapshot.");

        var relations = new Dictionary<(string Schema, string Name), HashSet<string>>();
        foreach (var relation in snapshot.Relations)
        {
            if (relation is null || !Name(relation.Schema) || !PersistentSchema(relation.Schema) || !Name(relation.Name) ||
                relations.ContainsKey((relation.Schema, relation.Name)))
                throw new InvalidDataException("Invalid PostgreSQL schema relation.");
            relations.Add((relation.Schema, relation.Name), ValidateColumns(relation.Columns));
        }

        var routines = new HashSet<(string Schema, string Name, bool IsFunction, string Types)>();
        foreach (var routine in snapshot.Routines)
        {
            if (routine is null || !Name(routine.Schema) || !PersistentSchema(routine.Schema) || !Name(routine.Name))
                throw new InvalidDataException("Invalid PostgreSQL schema routine.");
            ValidateColumns(routine.Parameters);
            var signature = JsonSerializer.Serialize(routine.Parameters.Select(parameter => parameter.TypeName));
            if (!routines.Add((routine.Schema, routine.Name, routine.IsFunction, signature)))
                throw new InvalidDataException("Duplicate PostgreSQL routine signature.");
        }

        foreach (var foreignKey in snapshot.ForeignKeys)
        {
            if (foreignKey is null || !Name(foreignKey.SourceSchema) || !Name(foreignKey.SourceTable) ||
                !Name(foreignKey.TargetSchema) || !Name(foreignKey.TargetTable) || foreignKey.SourceColumns is null ||
                foreignKey.TargetColumns is null || foreignKey.SourceColumns.Count is < 1 or > 1024 ||
                foreignKey.SourceColumns.Count != foreignKey.TargetColumns.Count ||
                !relations.TryGetValue((foreignKey.SourceSchema, foreignKey.SourceTable), out var source) ||
                !relations.TryGetValue((foreignKey.TargetSchema, foreignKey.TargetTable), out var target) ||
                foreignKey.SourceColumns.Any(column => !Name(column) || !source.Contains(column)) ||
                foreignKey.TargetColumns.Any(column => !Name(column) || !target.Contains(column)))
                throw new InvalidDataException("Invalid PostgreSQL schema foreign key.");
        }

        if (snapshot.Types.Any(type => !Name(type)) || snapshot.Types.Distinct(StringComparer.Ordinal).Count() != snapshot.Types.Count)
            throw new InvalidDataException("Invalid PostgreSQL schema type.");
    }

    private static string ExtractFrame(string text)
    {
        if (text is null || text.Length > MaximumResultCharacters)
            throw new InvalidDataException("PostgreSQL schema result exceeds the limit.");
        using var reader = new StringReader(text);
        var lineNumber = 0;
        var delimiter = -1;
        var trailingDelimiter = false;
        string? frame = null;
        while (reader.ReadLine() is { } line)
        {
            var content = line.AsSpan().Trim(' ');
            if (content.IsEmpty) continue;
            if (lineNumber == 0)
            {
                delimiter = line.IndexOf('|');
                var heading = delimiter < 0 ? ReadOnlySpan<char>.Empty : line.AsSpan(delimiter + 1).Trim(' ');
                trailingDelimiter = heading.EndsWith("|", StringComparison.Ordinal);
                if (trailingDelimiter) heading = heading[..^1].TrimEnd(' ');
                if (delimiter < ColumnName.Length || !line.AsSpan(0, delimiter).Trim(' ').SequenceEqual("Name") ||
                    !heading.SequenceEqual("Row #1"))
                    throw new InvalidDataException("Unexpected PostgreSQL schema record header.");
            }
            else if (lineNumber == 1)
            {
                var separator = line.Length <= delimiter ? ReadOnlySpan<char>.Empty : line.AsSpan(delimiter + 1).TrimEnd(' ');
                if (trailingDelimiter && !separator.EndsWith("+", StringComparison.Ordinal))
                    throw new InvalidDataException("Missing PostgreSQL schema record border.");
                if (trailingDelimiter) separator = separator[..^1];
                if (line.Length <= delimiter + 6 || line[delimiter] != '+' ||
                    !AllDashes(line.AsSpan(0, delimiter)) || !AllDashes(separator))
                    throw new InvalidDataException("Unexpected PostgreSQL schema record separator.");
            }
            else if (lineNumber == 2)
            {
                if (line.IndexOf('|') != delimiter || !line.AsSpan(0, delimiter).Trim(' ').SequenceEqual(ColumnName))
                    throw new InvalidDataException("Unexpected PostgreSQL schema result column.");
                var value = line.AsSpan(delimiter + 1).Trim(' ');
                if (trailingDelimiter && !value.EndsWith("|", StringComparison.Ordinal))
                    throw new InvalidDataException("Missing PostgreSQL schema record border.");
                if (trailingDelimiter) value = value[..^1].TrimEnd(' ');
                frame = value.ToString();
            }
            else throw new InvalidDataException("PostgreSQL schema result contains extra records.");
            lineNumber++;
        }
        return lineNumber == 3 && frame is not null ? frame : throw new InvalidDataException("Incomplete PostgreSQL schema record.");
    }

    private static HashSet<string> ValidateColumns(IReadOnlyList<SqlCatalogColumn> columns)
    {
        if (columns is null || columns.Count > 32768) throw new InvalidDataException("Invalid PostgreSQL schema columns.");
        var previous = 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (column is null || !Name(column.Name) || !Name(column.TypeName) || column.Ordinal <= previous || !names.Add(column.Name))
                throw new InvalidDataException("Invalid PostgreSQL schema column order.");
            previous = column.Ordinal;
        }
        return names;
    }

    private static bool Name(string value) => !string.IsNullOrEmpty(value) && Text(value);
    private static bool PersistentSchema(string value) => !value.StartsWith("pg_temp_", StringComparison.Ordinal) &&
        !value.StartsWith("pg_toast", StringComparison.Ordinal);
    private static bool Text(string value) => value is not null && value.Length <= 32768 && !value.Contains('\0');
    private static bool IsHex(char value) => value is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
    private static bool AllDashes(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) return false;
        foreach (var character in value) if (character != '-') return false;
        return true;
    }

    private static void ValidateJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate PostgreSQL schema property.");
                ValidateJson(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > 100000) throw new InvalidDataException("PostgreSQL schema array exceeds the limit.");
            foreach (var item in element.EnumerateArray()) ValidateJson(item);
        }
        else if (element.ValueKind == JsonValueKind.String && !Text(element.GetString()!))
            throw new InvalidDataException("PostgreSQL schema string exceeds the limit.");
    }

    private static void ValidateShape(JsonElement root)
    {
        Properties(root, "version", "nonce", "identity", "snapshot");
        Kind(root.GetProperty("version"), JsonValueKind.Number);
        Kind(root.GetProperty("nonce"), JsonValueKind.String);
        var identity = root.GetProperty("identity");
        Properties(identity, "engine", "server", "machine", "instance", "database", "databaseId", "databaseGuid",
            "originalLogin", "login", "databaseUser", "defaultSchema", "collation", "visibility");
        foreach (var property in identity.EnumerateObject())
            Kind(property.Value, property.Name == "databaseId" ? JsonValueKind.Number : JsonValueKind.String);

        var snapshot = root.GetProperty("snapshot");
        Properties(snapshot, "database", "defaultSchema", "caseSensitive", "relations", "routines", "foreignKeys", "types", "searchPath");
        Kind(snapshot.GetProperty("database"), JsonValueKind.String);
        Kind(snapshot.GetProperty("defaultSchema"), JsonValueKind.String);
        if (snapshot.GetProperty("caseSensitive").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Invalid PostgreSQL case sensitivity.");
        foreach (var relation in Array(snapshot.GetProperty("relations")))
        {
            Properties(relation, "schema", "name", "isView", "columns");
            Kind(relation.GetProperty("schema"), JsonValueKind.String);
            Kind(relation.GetProperty("name"), JsonValueKind.String);
            Boolean(relation.GetProperty("isView"));
            Columns(relation.GetProperty("columns"));
        }
        foreach (var routine in Array(snapshot.GetProperty("routines")))
        {
            Properties(routine, "schema", "name", "isFunction", "parameters");
            Kind(routine.GetProperty("schema"), JsonValueKind.String);
            Kind(routine.GetProperty("name"), JsonValueKind.String);
            Boolean(routine.GetProperty("isFunction"));
            Columns(routine.GetProperty("parameters"));
        }
        foreach (var foreignKey in Array(snapshot.GetProperty("foreignKeys")))
        {
            Properties(foreignKey, "sourceSchema", "sourceTable", "targetSchema", "targetTable", "sourceColumns", "targetColumns");
            foreach (var property in foreignKey.EnumerateObject())
                if (property.Name is "sourceColumns" or "targetColumns") Strings(property.Value);
                else Kind(property.Value, JsonValueKind.String);
        }
        Strings(snapshot.GetProperty("types"));
        Strings(snapshot.GetProperty("searchPath"));
    }

    private static void Columns(JsonElement columns)
    {
        foreach (var column in Array(columns))
        {
            Properties(column, "name", "typeName", "nullable", "ordinal");
            Kind(column.GetProperty("name"), JsonValueKind.String);
            Kind(column.GetProperty("typeName"), JsonValueKind.String);
            Boolean(column.GetProperty("nullable"));
            Kind(column.GetProperty("ordinal"), JsonValueKind.Number);
        }
    }

    private static void Strings(JsonElement value)
    {
        foreach (var item in Array(value)) Kind(item, JsonValueKind.String);
    }

    private static JsonElement.ArrayEnumerator Array(JsonElement value)
    {
        Kind(value, JsonValueKind.Array);
        return value.EnumerateArray();
    }

    private static void Boolean(JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Invalid PostgreSQL schema boolean.");
    }

    private static void Kind(JsonElement value, JsonValueKind kind)
    {
        if (value.ValueKind != kind) throw new InvalidDataException("Invalid PostgreSQL schema property type.");
    }

    private static void Properties(JsonElement value, params string[] names)
    {
        Kind(value, JsonValueKind.Object);
        var remaining = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
            if (!remaining.Remove(property.Name)) throw new InvalidDataException("Unexpected PostgreSQL schema property.");
        if (remaining.Count != 0) throw new InvalidDataException("Missing PostgreSQL schema property.");
    }

    private sealed record WireCatalog(int Version, string Nonce, SqlCatalogIdentity Identity, SqlCatalogSnapshot Snapshot);

    private const string QueryTemplate = """
        WITH database_context AS MATERIALIZED (
          SELECT d.oid::bigint AS database_id, d.datname::text AS database_name, d.datcollate::text AS collation,
            COALESCE((SELECT path.schema_name::text
              FROM pg_catalog.unnest(pg_catalog.current_schemas(false)) WITH ORDINALITY AS path(schema_name, ordinal)
              WHERE path.schema_name NOT LIKE 'pg!_temp!_%' ESCAPE '!' AND path.schema_name NOT LIKE 'pg!_toast%' ESCAPE '!'
              ORDER BY path.ordinal LIMIT 1), '')::text AS default_schema,
            pg_catalog.host(pg_catalog.inet_server_addr()) AS address, pg_catalog.inet_server_port() AS port,
            ARRAY(SELECT path.schema_name::text
              FROM pg_catalog.unnest(pg_catalog.current_schemas(true)) WITH ORDINALITY AS path(schema_name, ordinal)
              WHERE path.schema_name NOT LIKE 'pg!_temp!_%' ESCAPE '!' AND path.schema_name NOT LIKE 'pg!_toast%' ESCAPE '!'
              ORDER BY path.ordinal) AS search_path
          FROM pg_catalog.pg_database AS d WHERE d.datname = pg_catalog.current_database()
        ), visible_relations AS MATERIALIZED (
          SELECT c.oid, c.relnamespace, c.relname, c.relkind
          FROM pg_catalog.pg_class AS c
          INNER JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
          WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f')
            AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            AND n.nspname NOT LIKE 'pg!_toast%' ESCAPE '!'
            AND n.nspname NOT LIKE 'pg!_temp!_%' ESCAPE '!'
            AND pg_catalog.has_schema_privilege(n.oid, 'USAGE')
            AND (pg_catalog.has_table_privilege(c.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                 OR pg_catalog.has_any_column_privilege(c.oid, 'SELECT,INSERT,UPDATE,REFERENCES'))
        ), relation_columns AS MATERIALIZED (
          SELECT a.attrelid, pg_catalog.jsonb_agg(pg_catalog.jsonb_build_object(
            'name', a.attname::text, 'typeName', pg_catalog.format_type(a.atttypid, a.atttypmod),
            'nullable', NOT (a.attnotnull OR COALESCE(t.typnotnull, false)), 'ordinal', a.attnum::integer)
            ORDER BY a.attnum) AS value
          FROM visible_relations AS c
          INNER JOIN pg_catalog.pg_attribute AS a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
          LEFT JOIN pg_catalog.pg_type AS t ON t.oid = a.atttypid
          GROUP BY a.attrelid
        ), relations AS MATERIALIZED (
          SELECT COALESCE(pg_catalog.jsonb_agg(pg_catalog.jsonb_build_object(
            'schema', n.nspname::text, 'name', c.relname::text, 'isView', c.relkind IN ('v', 'm'),
            'columns', COALESCE(a.value, '[]'::jsonb))
            ORDER BY pg_catalog.array_position(pg_catalog.current_schemas(false), n.nspname) NULLS LAST, c.oid), '[]'::jsonb) AS value
          FROM visible_relations AS c
          INNER JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
          LEFT JOIN relation_columns AS a ON a.attrelid = c.oid
        ), visible_routines AS MATERIALIZED (
          SELECT p.oid, p.pronamespace, p.proname, p.prokind, p.proallargtypes, p.proargtypes, p.proargnames, p.proargmodes
          FROM pg_catalog.pg_proc AS p
          INNER JOIN pg_catalog.pg_namespace AS n ON n.oid = p.pronamespace
          WHERE n.nspname NOT IN ('pg_catalog', 'information_schema')
            AND n.nspname NOT LIKE 'pg!_toast%' ESCAPE '!'
            AND n.nspname NOT LIKE 'pg!_temp!_%' ESCAPE '!'
            AND pg_catalog.has_schema_privilege(n.oid, 'USAGE')
            AND pg_catalog.has_function_privilege(p.oid, 'EXECUTE')
        ), routine_parameters AS MATERIALIZED (
          SELECT p.oid, pg_catalog.jsonb_agg(pg_catalog.jsonb_build_object(
            'name', COALESCE(NULLIF(p.proargnames[a.ordinal::integer], ''), '$' || a.ordinal::text),
            'typeName', pg_catalog.format_type(a.type_oid, NULL), 'nullable', true, 'ordinal', a.ordinal::integer)
            ORDER BY a.ordinal) AS value
          FROM visible_routines AS p
          CROSS JOIN LATERAL pg_catalog.unnest(COALESCE(p.proallargtypes, p.proargtypes::oid[]))
            WITH ORDINALITY AS a(type_oid, ordinal)
          WHERE p.proargmodes IS NULL OR p.proargmodes[a.ordinal::integer] IN ('i', 'b', 'v')
          GROUP BY p.oid
        ), routines AS MATERIALIZED (
          SELECT COALESCE(pg_catalog.jsonb_agg(pg_catalog.jsonb_build_object(
            'schema', n.nspname::text, 'name', p.proname::text, 'isFunction', p.prokind <> 'p',
            'parameters', COALESCE(a.value, '[]'::jsonb)) ORDER BY p.oid), '[]'::jsonb) AS value
          FROM visible_routines AS p
          INNER JOIN pg_catalog.pg_namespace AS n ON n.oid = p.pronamespace
          LEFT JOIN routine_parameters AS a ON a.oid = p.oid
        ), foreign_key_pairs AS MATERIALIZED (
          SELECT k.oid, sn.nspname::text AS source_schema, sc.relname::text AS source_table,
            tn.nspname::text AS target_schema, tc.relname::text AS target_table,
            pair.ordinal, sa.attname::text AS source_column, ta.attname::text AS target_column
          FROM pg_catalog.pg_constraint AS k
          INNER JOIN visible_relations AS sc ON sc.oid = k.conrelid
          INNER JOIN pg_catalog.pg_namespace AS sn ON sn.oid = sc.relnamespace
          INNER JOIN visible_relations AS tc ON tc.oid = k.confrelid
          INNER JOIN pg_catalog.pg_namespace AS tn ON tn.oid = tc.relnamespace
          CROSS JOIN LATERAL pg_catalog.generate_subscripts(k.conkey, 1) AS pair(ordinal)
          INNER JOIN pg_catalog.pg_attribute AS sa ON sa.attrelid = k.conrelid AND sa.attnum = k.conkey[pair.ordinal]
          INNER JOIN pg_catalog.pg_attribute AS ta ON ta.attrelid = k.confrelid AND ta.attnum = k.confkey[pair.ordinal]
          WHERE k.contype = 'f'
        ), foreign_key_objects AS MATERIALIZED (
          SELECT oid, pg_catalog.jsonb_build_object('sourceSchema', source_schema, 'sourceTable', source_table,
            'targetSchema', target_schema, 'targetTable', target_table,
            'sourceColumns', pg_catalog.jsonb_agg(source_column ORDER BY ordinal),
            'targetColumns', pg_catalog.jsonb_agg(target_column ORDER BY ordinal)) AS value
          FROM foreign_key_pairs GROUP BY oid, source_schema, source_table, target_schema, target_table
        ), foreign_keys AS MATERIALIZED (
          SELECT COALESCE(pg_catalog.jsonb_agg(value ORDER BY oid), '[]'::jsonb) AS value FROM foreign_key_objects
        ), types AS MATERIALIZED (
          SELECT COALESCE(pg_catalog.jsonb_agg(
            CASE WHEN n.nspname = 'pg_catalog' AND t.typname <> 'char' THEN pg_catalog.quote_ident(t.typname)
              ELSE pg_catalog.quote_ident(n.nspname) || '.' || pg_catalog.quote_ident(t.typname) END
            ORDER BY n.nspname, t.typname), '[]'::jsonb) AS value
          FROM pg_catalog.pg_type AS t
          INNER JOIN pg_catalog.pg_namespace AS n ON n.oid = t.typnamespace
          WHERE t.typtype IN ('b', 'c', 'd', 'e', 'r', 'm') AND t.typisdefined
            AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg!_toast%' ESCAPE '!'
            AND n.nspname NOT LIKE 'pg!_temp!_%' ESCAPE '!'
            AND pg_catalog.has_schema_privilege(n.oid, 'USAGE') AND pg_catalog.has_type_privilege(t.oid, 'USAGE')
            AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type AS element WHERE element.typarray = t.oid)
        ), visibility AS MATERIALIZED (
          SELECT pg_catalog.jsonb_build_object(
            'roles', COALESCE((SELECT pg_catalog.jsonb_agg(r.rolname::text ORDER BY r.rolname)
              FROM pg_catalog.pg_roles AS r WHERE pg_catalog.pg_has_role(r.oid, 'USAGE')), '[]'::jsonb),
            'searchPathSetting', pg_catalog.current_setting('search_path'), 'searchPath', d.search_path,
            'roleSetting', pg_catalog.current_setting('role'), 'rowSecurity', pg_catalog.current_setting('row_security'))::text AS value
          FROM database_context AS d
        ), catalog AS MATERIALIZED (
          SELECT d.database_id, d.address, d.port, pg_catalog.jsonb_build_object(
            'version', 1, 'nonce', '__NONCE__',
            'identity', pg_catalog.jsonb_build_object('engine', 'postgres', 'server', d.address || ':' || d.port::text,
              'machine', d.address, 'instance', d.port::text, 'database', d.database_name, 'databaseId', d.database_id,
              'databaseGuid', '', 'originalLogin', session_user::text, 'login', current_user::text,
              'databaseUser', current_user::text, 'defaultSchema', d.default_schema, 'collation', d.collation, 'visibility', v.value),
            'snapshot', pg_catalog.jsonb_build_object('database', d.database_name, 'defaultSchema', d.default_schema,
              'caseSensitive', true, 'relations', r.value, 'routines', p.value, 'foreignKeys', f.value,
              'types', t.value, 'searchPath', d.search_path))::text AS payload
          FROM database_context AS d CROSS JOIN relations AS r CROSS JOIN routines AS p
          CROSS JOIN foreign_keys AS f CROSS JOIN types AS t CROSS JOIN visibility AS v
        ), payload AS MATERIALIZED (
          SELECT database_id, address, port, pg_catalog.convert_to(payload, 'UTF8') AS bytes FROM catalog
        ), measured AS MATERIALIZED (
          SELECT database_id, address, port, bytes, pg_catalog.octet_length(bytes) AS byte_count FROM payload
        )
        SELECT CASE
          WHEN byte_count > 2097152 THEN 'ZEAPG1|__NONCE__|ERROR|CatalogTooLarge'
          WHEN database_id NOT BETWEEN 1 AND 2147483647 OR address IS NULL OR port IS NULL OR port NOT BETWEEN 1 AND 65535
            THEN 'ZEAPG1|__NONCE__|ERROR|UnsupportedIdentity'
          ELSE 'ZEAPG1|__NONCE__|' || byte_count::text || '|' || pg_catalog.encode(pg_catalog.sha256(bytes), 'hex') ||
            '|' || pg_catalog.encode(bytes, 'hex') || '|END'
          END AS "ZeaSchemaPayload"
        FROM measured;
        """;
}
