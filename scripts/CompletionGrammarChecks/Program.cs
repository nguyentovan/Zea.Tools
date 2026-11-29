using Zea.SqlFormat;
using Zea.SqlFormat.Completion;

if (args.Length > 0)
{
    var dialect = args[0] == "--postgres" ? "postgres" : "tsql";
    foreach (var sql in args.Where(arg => arg != "--postgres"))
    {
        var caret = sql.IndexOf('|');
        var inspection = CompletionGrammarInspector.Inspect(sql.Replace("|", ""), caret, dialect);
        Console.WriteLine($"{sql}: {inspection}");
        Console.WriteLine(string.Join(", ", inspection.ExpectedWords));
    }
    return;
}

var checks = 0;
var formattingSamples = new Dictionary<string, string>
{
    ["tsql"] = "select p.Id,p.Name from dbo.Person p where p.Id=1 order by p.Name",
    ["postgres"] = "select p.id,p.name from public.person p where p.id=1 order by p.name"
};
var formattedBefore = formattingSamples.ToDictionary(p => p.Key, p => SqlFormatter.FormatSql(p.Value, p.Key));
Check("public API formats T-SQL", SqlFormatter.FormatSql("select 1,2", "tsql") == $"SELECT 1{Environment.NewLine}    ,2{Environment.NewLine}");
Check("public API formats PostgreSQL", SqlFormatter.FormatSql("select 1,2;", "postgres") == "select 1\n    ,2;");
Check("public API preserves T-SQL tokens", SqlFormatter.FormatPreservingTokens("SELECT N'Hoàng; -- O''Brien'", "tsql", validate: true, requireRightWay: false) == "SELECT N'Hoàng; -- O''Brien'");
Check("public API preserves PostgreSQL tokens", SqlFormatter.FormatPreservingTokens("SELECT r.from, r.select, r.where FROM r;", "postgres", validate: true, requireRightWay: false) == "SELECT r.from\n    ,r.select\n    ,r.where\nFROM r;");
Throws<UnsupportedSqlDialectException>("public API rejects an unsupported dialect", () => SqlFormatter.FormatSql("select 1", "mysql"), "Unsupported SQL dialect: mysql");
Throws<UnsupportedSqlDialectException>("preserved-token API rejects an unsupported dialect", () => SqlFormatter.FormatPreservingTokens("select 1", "mysql", validate: true, requireRightWay: false), "Unsupported SQL dialect: mysql");
Throws<FormatException>("public API reports a lexical diagnostic", () => SqlFormatter.FormatSql("do $tag$BEGIN END;", "postgres"), "Unterminated dollar-quoted string.");
Throws<FormatException>("preserved-token API reports a lexical diagnostic", () => SqlFormatter.FormatPreservingTokens("select 1 /* outer /* inner */", "postgres", validate: true, requireRightWay: false), "Unterminated block comment.");
foreach (var dialect in new[] { "tsql", "postgres" })
{
    Exact("ORDER requires only BY", "SELECT * FROM person ORDER |", ["BY"], dialect);
    Exact("GROUP requires only BY", "SELECT age FROM person GROUP |", ["BY"], dialect);
    Word("JOIN permits ON", "SELECT * FROM person p JOIN address a |", "ON", dialect);
    Reliable("FROM expects a table", "SELECT * FROM |", i => i.ExpectingTableReference && i.ExpectingTableSourceIntroduction, dialect);
    Reliable("SELECT expects a column", "SELECT | FROM person", i => i.ExpectingColumnReference && i.ExpectingColumnIntroduction, dialect);
    Reliable("WHERE expects a column", "SELECT * FROM person WHERE |", i => i.ExpectingColumnReference, dialect);
    Reliable("CAST expects a type", "SELECT CAST(age AS |) FROM person", i => i.ExpectingTypeName, dialect);
    Reliable("CREATE column expects a type", "CREATE TABLE person(age |)", i => i.ExpectingTypeName, dialect);
    Absent("FROM excludes nonreserved names", "SELECT * FROM |", "COMMITTED", dialect);
    Absent("SELECT excludes nonreserved names", "SELECT |", "SERIALIZABLE", dialect);
    Absent("ORDER excludes clause starts", "SELECT * FROM person ORDER |", "WHERE", dialect);
    Absent("GROUP excludes clause starts", "SELECT age FROM person GROUP |", "ORDER", dialect);
    Absent("JOIN ON excludes table keywords", "SELECT * FROM person p JOIN address a ON |", "JOIN", dialect);
    Reliable("ON expects join conditions", "SELECT * FROM person p JOIN address a ON |", i => i.ExpectingJoinCondition && i.ExpectingColumnReference, dialect);
    Reliable("qualified column keeps caller context", "SELECT p.| FROM person p", i => i.ExpectingColumnReference, dialect);
    Reliable("qualified table keeps caller context", "SELECT * FROM public.|", i => i.ExpectingTableReference, dialect);
    Word("nested ORDER keeps its caller", "SELECT * FROM (SELECT age FROM person ORDER |) x", "BY", dialect);
    Word("completed subquery returns to caller", "SELECT * FROM (SELECT age FROM person) p ORDER |", "BY", dialect);
    Reliable("ORDER BY expects a column", "SELECT age FROM person ORDER BY |", i => i.ExpectingColumnReference, dialect);
    Reliable("GROUP BY expects a column", "SELECT age FROM person GROUP BY |", i => i.ExpectingColumnReference, dialect);
    Reliable("comma starts the next projection", "SELECT age, | FROM person", i => i.ExpectingColumnReference, dialect);
    Exact("completed comments preserve grammar", "SELECT * FROM person /* ignored JOIN */ ORDER |", ["BY"], dialect);
    Exact("completed string preserves grammar", "SELECT 'JOIN WHERE' FROM person ORDER |", ["BY"], dialect);
    Exact("CRLF preserves grammar", "SELECT *\r\nFROM person\r\nORDER |", ["BY"], dialect);
    Exact("completed statements preserve grammar", "SELECT * FROM person; SELECT * FROM address ORDER |", ["BY"], dialect);
    Exact("current word is the filter", "SELECT * FROM person ORDER B|Y age", ["BY"], dialect);
    Exact("suffix cannot change prefix expectations", "SELECT * FROM person ORDER |BY age; DROP TABLE elsewhere", ["BY"], dialect);
    Exact("accented UTF-16 name", "SELECT * FROM personne_âgée ORDER |", ["BY"], dialect);
    Exact("surrogate pair inside a comment", "SELECT * FROM person /* \U0001F600 */ ORDER |", ["BY"], dialect);
    Flag("statement keywords survive conservative inspection", "|", i => i.ExpectedWords.Contains("SELECT") && !i.ExpectingColumnReference, dialect);
    Flag("missing predicate lookahead is unreliable", "SELECT * FROM person |", i => !i.IsReliable, dialect);
    Flag("bad prefix falls back", "SELECT * FROM ) WHERE |", i => !i.IsReliable, dialect);
    Flag("unfinished string falls back", "SELECT 'unfinished|", i => !i.IsReliable, dialect);
    Flag("line comment falls back", "SELECT * FROM person -- ignored|", i => !i.IsReliable, dialect);
    Flag("block comment falls back", "SELECT * FROM person /* ignored|", i => !i.IsReliable, dialect);
    Flag("incomplete quoted identifier falls back", "SELECT \"unfinished|", i => !i.IsReliable, dialect);
    if (dialect == "postgres")
        Flag("incomplete dollar quoted string falls back", "SELECT $$unfinished|", i => !i.IsReliable, dialect);
    Flag("unknown character falls back", "SELECT \u0001 |", i => !i.IsReliable, dialect);
    Flag("excessive nesting falls back", "SELECT " + new string('(', 200) + "|", i => !i.IsReliable, dialect);
    Flag("token budget falls back", "SELECT " + string.Concat(Enumerable.Repeat("age, ", 1_100)) + "|", i => !i.IsReliable, dialect);
    Flag("character budget falls back", new string(' ', 40_000) + "|", i => !i.IsReliable, dialect);
    var largeSuffix = "SELECT * FROM person ORDER |" + new string(' ', 100_000);
    Exact("large suffix does not consume prefix budget", largeSuffix, ["BY"], dialect);
    var first = Inspect("SELECT * FROM person GROUP |", dialect);
    for (var repeat = 0; repeat < 8; repeat++)
    {
        var again = Inspect("SELECT * FROM person GROUP |", dialect);
        Check($"{dialect} deterministic result", first.IsReliable == again.IsReliable &&
            first.ExpectedWords.SequenceEqual(again.ExpectedWords) && first.ExpectingColumnReference == again.ExpectingColumnReference);
    }
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    const string cancellableQuery = "SELECT * FROM person ORDER ";
    Throws<OperationCanceledException>($"{dialect} cancellation", () => CompletionGrammarInspector.Inspect(cancellableQuery, cancellableQuery.Length, dialect, canceled.Token));
    Throws<OperationCanceledException>($"{dialect} cancellation precedes budget fallback", () => CompletionGrammarInspector.Inspect(new string(' ', 40_000), 40_000, dialect, canceled.Token));
}
Check("tsql enables TOP", Inspect("SELECT |", "tsql").ExpectedWords.Contains("TOP"));
Check("postgres excludes TOP", !Inspect("SELECT |", "postgres").ExpectedWords.Contains("TOP"));
foreach (var dialect in new[] { "tsql", "sqlserver", "mssql", "t-sql", "postgres", "postgresql", "pgsql" })
    foreach (var selector in new[] { dialect, dialect.ToUpperInvariant() })
        Exact("alias resolves", "SELECT * FROM person ORDER |", ["BY"], selector);
foreach (var selector in new[] { "", " ", " tsql", "postgres ", "mysql", "oracle", "sqlite", "ansi", "zea-unsupported" })
{
    Check("unsupported inspection is unavailable " + selector,
        ReferenceEquals(Inspect("SELECT * FROM person ORDER |", selector), CompletionGrammarInspection.Unavailable));
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    Throws<ArgumentOutOfRangeException>("unsupported invalid caret precedes cancellation", () => CompletionGrammarInspector.Inspect("SELECT", -1, selector, canceled.Token));
    Throws<OperationCanceledException>("unsupported cancellation precedes fallback", () => CompletionGrammarInspector.Inspect("SELECT", 6, selector, canceled.Token));
}
Check("caret between surrogate code units falls back", !CompletionGrammarInspector.Inspect("/*\U0001F600*/", 3).IsReliable);
Throws<ArgumentOutOfRangeException>("negative caret", () => CompletionGrammarInspector.Inspect("SELECT", -1));
Throws<ArgumentOutOfRangeException>("past end caret", () => CompletionGrammarInspector.Inspect("SELECT", 7));
Throws<ArgumentNullException>("null text", () => CompletionGrammarInspector.Inspect(null!, 0));
Throws<ArgumentNullException>("null dialect precedes invalid caret", () => CompletionGrammarInspector.Inspect("SELECT", -1, null!));
var concurrentErrors = new System.Collections.Concurrent.ConcurrentQueue<string>();
Parallel.For(0, 32, index =>
{
    var dialect = index % 2 == 0 ? "tsql" : "postgres";
    var inspected = Inspect("SELECT * FROM person ORDER |", dialect);
    if (!inspected.IsReliable || !inspected.ExpectedWords.SequenceEqual(["BY"])) concurrentErrors.Enqueue(dialect);
});
Check("concurrent dialect requests do not share caller state", concurrentErrors.IsEmpty);
foreach (var sample in formattingSamples)
    Check($"{sample.Key} formatter output is unchanged after inspection", formattedBefore[sample.Key].Length > 0 &&
        formattedBefore[sample.Key] == SqlFormatter.FormatSql(sample.Value, sample.Key));
Console.WriteLine($"Passed {checks} grammar inspection checks.");

CompletionGrammarInspection Inspect(string marked, string dialect)
{
    var caret = marked.IndexOf('|');
    if (caret < 0) throw new InvalidOperationException("A check needs a caret marker.");
    return CompletionGrammarInspector.Inspect(marked.Remove(caret, 1), caret, dialect);
}

void Word(string name, string marked, string word, string dialect) =>
    Flag(name, marked, i => i.ExpectedWords.Contains(word), dialect);

void Absent(string name, string marked, string word, string dialect) =>
    Reliable(name, marked, i => !i.ExpectedWords.Contains(word), dialect);

void Exact(string name, string marked, string[] words, string dialect) =>
    Reliable(name, marked, i => i.ExpectedWords.SequenceEqual(words), dialect);

void Reliable(string name, string marked, Func<CompletionGrammarInspection, bool> predicate, string dialect) =>
    Flag(name, marked, i => i.IsReliable && predicate(i), dialect);

void Flag(string name, string marked, Func<CompletionGrammarInspection, bool> predicate, string dialect)
{
    var result = Inspect(marked, dialect);
    if (!predicate(result)) throw new InvalidOperationException($"{dialect} {name}: {result}; {string.Join(", ", result.ExpectedWords)}");
    checks++;
}

void Check(string name, bool passed)
{
    if (!passed) throw new InvalidOperationException(name);
    checks++;
}

void Throws<T>(string name, Action action, string? diagnostic = null) where T : Exception
{
    try { action(); }
    catch (T error)
    {
        if (diagnostic != null && !error.Message.Contains(diagnostic, StringComparison.Ordinal))
            throw new InvalidOperationException($"{name}: {error.Message}");
        checks++;
        return;
    }
    throw new InvalidOperationException(name);
}
