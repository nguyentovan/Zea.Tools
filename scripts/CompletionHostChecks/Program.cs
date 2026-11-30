using Zea.SqlIntegration;
using Zea.SqlIntegration.Completion;

foreach (var (expected, drivers) in new (string, string[])[]
{
    ("tsql", ["SQL Server", "MS SQL Server", "Microsoft SQL Server", "Azure SQL Server", "SQL Server (deprecated)",
        "Azure SQL Server (deprecated)", "SQL Server (old driver, MS)", "SQL Server (old driver, jTDS)"]),
    ("postgres", ["PostgreSQL", "PostgreSQL (old)", "Google Cloud SQL - PostgreSQL"])
})
    foreach (var driver in drivers)
    {
        Require(DBeaverSqlDialect.Parse("Type: " + driver) == expected, "Supported driver must resolve to its canonical dialect.");
        Require(DBeaverSqlDialect.Parse("Connection: fixture\r\nType: \tGroup / Nested / " + driver.ToUpperInvariant() + "  \r\nDatabase: db") == expected,
            "Driver recognition must retain metadata trimming, case folding and the final segment rule.");
    }
foreach (var help in new[] { "", "Connection: fixture", "Type: \t\r\n", "Type: Unknown Driver", "Type: MySQL",
    "Type: MySQL 5 (legacy)", "Type: Oracle", "Type: SQLite", "Type: Apache Hive", "Type: Google BigQuery" })
{
    try { DBeaverSqlDialect.Parse(help); throw new Exception("Unsupported or missing driver metadata was accepted."); }
    catch (InvalidOperationException) { }
}

var actual = DBeaverConnectionContext.Parse("Script: /General/Scripts/Script.sql\nConnection: postgres\nType: PostgreSQL\nURL: jdbc:postgresql://localhost:5432/postgres\nDatabase: zea_pg_hospital_port\nSchema: public");
Require(actual.Database == "zea_pg_hospital_port" && actual.Schema == "public", "Selected database must take precedence over JDBC URL database.");
var quoted = DBeaverConnectionContext.Parse("Database: Odd Database\r\nSchema: Odd Schema\r\n");
Require(quoted.Database == "Odd Database" && quoted.Schema == "Odd Schema", "Connection hints preserve identifier spelling and spaces.");
var absent = DBeaverConnectionContext.Parse("Connection: Database: fake\nURL: jdbc:postgresql://localhost/postgres");
Require(absent.Database is null && absent.Schema is null, "Missing context must not be inferred from display name or URL.");
var empty = DBeaverConnectionContext.Parse("Database: \r\nSchema: \t\r\n");
Require(empty.Database is null && empty.Schema is null, "Empty context is unbound.");
var snapshot = new SqlEditorSnapshot(1, 2, "editor", "select 1", 8, 8, 0, "postgres", new(1, 2, 1, 16), "db", "public");
Require(snapshot != snapshot with { SchemaHint = "other" }, "A schema change invalidates the captured context.");
Require(actual.Host == "localhost" && actual.Port == 5432, "Endpoint hints follow the selected JDBC connection.");
Require(EditorConnectionHints.SsmsServer("SQLQuery2.sql - (localdb)\\..ZeaTsqlHospital (user (77))*", "ZeaTsqlHospital") == "(localdb)\\.", "SSMS endpoint keeps the LocalDB instance separator.");
Require(EditorConnectionHints.SsmsServer("SQLQuery2.sql - ...server.db (user)", "db") is null, "Truncated titles must not bind a metadata connection.");
await HostSchedulingChecks.RunAsync();
DBeaverSwtChecks.Run();
UiaSqlTextChecks.Run();
SsmsCatalogRestoreChecks.Run();
SqlCatalogInputChecks.Run();
Console.WriteLine("Host context, SWT, provider failure, and cleanup checks passed.");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
