using System.Collections;
using Zea.SqlFormat.Completion;

internal static class PreparedCompletionChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
        [
            new("dbo", "Customer", false, [new("Id", "int"), new("Name", "nvarchar"), new("RegionId", "int")]),
            new("dbo", "Region", false, [new("RegionId", "int"), new("RegionName", "nvarchar")]),
            new("sales", "Customer", false, [new("SalesCode", "varchar")]),
            new("dbo", "Orders", false, [new("CustomerId", "int"), new("Total", "decimal")])
        ], [new("dbo", "CalculateTax", true, [])],
        [new("dbo", "Orders", "dbo", "Customer", ["CustomerId"], ["Id"])]);

        check("prepared backspace restores the full candidate universe", () =>
        {
            var prepared = engine.Prepare(Request("SELECT Na| FROM dbo.Customer c"), catalog);
            Require(prepared.CanRefilter, "Expression site was not reusable");
            Require(!prepared.Initial.Items.Any(i => i.Label == "Id"), "Fixture did not initially exclude Id");
            Require(prepared.TryFilter("", 0, out var restored), "Backspace was rejected");
            Require(restored.Items.Any(i => i.Label == "Id"), "Backspace lost an initially filtered column");
            Equal(engine.Complete(Request("SELECT | FROM dbo.Customer c"), catalog), restored);
        });

        foreach (var marked in new[]
        {
            "|", "SELECT | FROM dbo.Customer c", "WITH p AS (SELECT Id, Name FROM dbo.Customer) SELECT p.| FROM p",
            "SELECT * FROM |", "SELECT * FROM dbo.|", "SELECT * FROM dbo.Customer WHERE |"
        })
            check("prepared empty slot " + marked, () =>
            {
                var prepared = engine.Prepare(Request(marked), catalog);
                Require(prepared.CanRefilter, "Empty slot was not reusable");
                var word = marked == "|" ? "se" : marked.Contains("FROM dbo.|") || marked.EndsWith("FROM |") ? "Cus" : "Na";
                Require(prepared.TryFilter(word, word.Length, out var batch), "First character continuation was rejected");
                Equal(engine.Complete(prepared.CreateRequest(word, word.Length), catalog), batch);
            });

        foreach (var marked in new[]
        {
            "SELECT Na| FROM dbo.Customer c",
            "SELECT c.Na| FROM dbo.Customer c",
            "SELECT * FROM Cus|",
            "SELECT * FROM dbo.Cus| c",
            "SELECT * FROM dbo.Customer WHERE Na|=1",
            "SELECT Name AS CustomerName FROM dbo.Customer ORDER BY Cus|",
            "UPDATE c SET Na| FROM dbo.Customer c",
            "INSERT INTO dbo.Customer (Na|) VALUES (1)",
            "SELECT COALESCE(Na|, 1) FROM dbo.Customer c",
            "SELECT d.É| FROM (SELECT 1 AS État) d",
            "se|"
        })
            check("prepared filtered results agree with Complete " + marked, () =>
            {
                var prepared = engine.Prepare(Request(marked), catalog);
                Require(prepared.CanRefilter, "Ordinary name site was not reusable");
                foreach (var word in new[] { "", "N", "Na", "name", "NAME", "re", "RI", "É", "cu", "cal", "SEL", "zzzz" })
                {
                    Require(prepared.TryFilter(word, word.Length, out var batch), "Name was rejected " + word);
                    Equal(engine.Complete(prepared.CreateRequest(word, word.Length), catalog), batch);
                }
            });

        check("prepared middle of name preserves suffix and whole-token edits", () =>
        {
            var prepared = engine.Prepare(Request("-- 😀\r\nSELECT c.Na|me FROM dbo.Customer c"), catalog);
            Require(prepared.TryFilter("Namme", 3, out var batch), "Middle insertion was rejected");
            var request = prepared.CreateRequest("Namme", 3);
            Require(request.Text == "-- 😀\r\nSELECT c.Namme FROM dbo.Customer c", "Predicted full text changed outside the word");
            Require(prepared.TryMatch(request, out var word, out var caret) && word == "Namme" && caret == 3,
                "Authoritative capture did not match a middle insertion");
            Equal(engine.Complete(request, catalog), batch);
            var item = batch.Items.Single(i => i.Kind == CompletionKind.Column && i.Label == "Name");
            Require(item.Edit.ExpectedText == "Namme" && item.Edit.Span.Length == 5, "Edit did not replace the entire current token");
            var edited = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
            Require(edited == "-- 😀\r\nSELECT c.Name FROM dbo.Customer c", "Whole-token commit retained a suffix");
            Require(!prepared.TryFilter("Name", 3, out _), "Caret move changed the captured suffix");
            Require(!prepared.TryFilter("Named", 2, out _), "Edit after the captured caret was accepted");
        });

        check("prepared function edit preserves existing parentheses and caret", () =>
        {
            foreach (var marked in new[] { "SELECT Ca|", "SELECT Ca|lculateTax(1)" })
            {
                var prepared = engine.Prepare(Request(marked), catalog);
                var word = "CalculateTax";
                var caret = marked.Contains("(1)") ? 2 : word.Length;
                Require(prepared.TryFilter(word, caret, out var batch), "Function continuation was rejected");
                Equal(engine.Complete(prepared.CreateRequest(word, caret), catalog), batch);
                var item = batch.Items.Single(i => i.Label == "CalculateTax");
                Require(item.Edit.NewText == (marked.Contains("(1)") ? "dbo.CalculateTax" : "dbo.CalculateTax()"), "Incorrect call insertion");
                Require(item.Edit.CaretInNewText == item.Edit.NewText.Length - (marked.Contains("(1)") ? 0 : 1), "Incorrect function caret");
            }
        });

        check("prepared keyword and built-in casing follows the current prefix", () =>
        {
            var prepared = engine.Prepare(Request("SELECT co|"), catalog);
            foreach (var word in new[] { "co", "CO", "cO", "" })
            {
                Require(prepared.TryFilter(word, word.Length, out var batch), "Case continuation was rejected");
                Equal(engine.Complete(prepared.CreateRequest(word, word.Length), catalog), batch);
                var builtin = batch.Items.Single(i => i.Label == "COALESCE");
                Require(builtin.Edit.NewText == (word == "co" ? "coalesce()" : "COALESCE()"), "Stale built-in casing");
            }
            var statement = engine.Prepare(Request("se|"), catalog);
            Require(statement.TryFilter("SE", 2, out var upper), "Uppercase statement prefix was rejected");
            Require(upper.Items.Single(i => i.Label == "SELECT").Edit.NewText == "SELECT", "Stale keyword casing");
        });

        check("prepared catalog objects are never revisited during filtering", () =>
        {
            var relations = new GuardedList<SqlCatalogRelation>(catalog.Relations);
            var routines = new GuardedList<SqlCatalogRoutine>(catalog.Routines);
            var guarded = catalog with { Relations = relations, Routines = routines };
            var prepared = engine.Prepare(Request("SELECT Na| FROM dbo.Customer c"), guarded);
            var reads = relations.Reads + routines.Reads;
            Require(reads > 0, "The preparation counter did not observe source reads");
            relations.RejectReads = routines.RejectReads = true;
            foreach (var word in new[] { "", "N", "Na", "Nam", "Name", "Nam", "Na", "N", "", "Ca" })
                Require(prepared.TryFilter(word, word.Length, out _), "Filter failed without catalog access");
            Require(relations.Reads + routines.Reads == reads, "Filter revisited the prepared sources");
            try { engine.Prepare(prepared.Source, guarded); throw new Exception("The counter could not detect another Prepare"); }
            catch (CatalogReadException) { }
        });

        check("prepared request match rejects edits outside the active token", () =>
        {
            var prepared = engine.Prepare(Request("SELECT Na| FROM dbo.Customer c"), catalog);
            var current = prepared.CreateRequest("Name", 4);
            Require(prepared.TryMatch(current, out var word, out var caret) && word == "Name" && caret == 4, "Valid capture did not match");
            foreach (var changed in new[]
            {
                current with { Text = "select" + current.Text[6..] },
                current with { Text = current.Text.Replace("Customer", "Orders", StringComparison.Ordinal) },
                current with { Text = current.Text + " " },
                current with { CaretOffset = current.CaretOffset - 1 },
                current with { Dialect = "postgres" },
                new CompletionRequest("x", 1),
                current with { CaretOffset = -1 }
            }) Require(!prepared.TryMatch(changed, out _, out _), "Unrelated capture matched " + changed);
        });

        check("prepared structural words and characters require preparation", () =>
        {
            var prepared = engine.Prepare(Request("SELECT Na| FROM dbo.Customer c"), catalog);
            foreach (var word in new[] { "FROM", "where", "SELECT", "N.a", "Na ", "[Name]", "\"Name\"", "`Name`", "@Name", "#Name", "Na\nme", "1Name", "Na😀" })
            {
                Require(!prepared.TryFilter(word, word.Length, out _), "Structural word was accepted " + word);
                var current = new CompletionRequest("SELECT " + word + " FROM dbo.Customer c", 7 + word.Length);
                Require(!prepared.TryMatch(current, out _, out _), "Structural capture was accepted " + word);
            }
            try { prepared.CreateRequest("Name.", 5); throw new Exception("Structural prediction was materialized"); }
            catch (ArgumentException) { }
            Require(!prepared.TryFilter("Name", -1, out _), "Negative word caret was accepted");
            Require(!prepared.TryFilter("Name", 5, out _), "Caret outside the word was accepted");
        });

        foreach (var marked in new[]
        {
            "SELECT c.[Na|me] FROM dbo.Customer c", "SELECT c.\"Na|me\" FROM dbo.Customer c",
            "SELECT Id AS Na| FROM dbo.Customer c", "SELECT Id Na| FROM dbo.Customer c",
            "SELECT Na| = Id FROM dbo.Customer c", "SELECT * FROM dbo.Customer Na|",
            "SELECT * FROM dbo.Customer AS Na|", "CREATE TABLE #Na| (Id int)", "DECLARE @Na| int",
            "SELECT *| FROM dbo.Customer c", "SELECT * FROM dbo.Customer c JOIN dbo.Orders o ON Na|",
            "SELECT 'Na|me'", "SELECT -- Na|", "SELECT c|.Name FROM dbo.Customer c", "SELECT q|'literal'",
            "SELECT |@CustomerId", "SELECT @|@CustomerId"
        })
            check("prepared unsafe site falls back " + marked, () =>
            {
                var request = Request(marked);
                var prepared = engine.Prepare(request, catalog);
                Require(!prepared.CanRefilter, "Unsafe site was reusable");
                Require(!prepared.TryFilter("Name", 4, out _), "Unsafe site filtered a prediction");
                Equal(engine.Complete(request, catalog), prepared.Initial);
                var word = request.Text.Substring(prepared.Span.Start, prepared.Span.Length);
                Require(ReferenceEquals(request, prepared.CreateRequest(word, request.CaretOffset - prepared.Span.Start)),
                    "An unchanged unsafe request could not be replayed");
            });

        check("prepared variable and temporary table sigils stay inside the token", () =>
        {
            foreach (var marked in new[]
            {
                "DECLARE @CustomerId int; SELECT @Cus|",
                "CREATE TABLE #items(Id int); SELECT * FROM #it|"
            })
            {
                var prepared = engine.Prepare(Request(marked), catalog);
                Require(prepared.CanRefilter, "Sigil continuation was not reusable");
                var sigil = marked.Contains("SELECT @") ? "@" : "#";
                foreach (var word in new[] { sigil, sigil + "i", sigil + "CustomerId" })
                {
                    Require(prepared.TryFilter(word, word.Length, out var batch), "Stable sigil was rejected");
                    Equal(engine.Complete(prepared.CreateRequest(word, word.Length), catalog), batch);
                }
                foreach (var word in new[] { "", "Name", "@@Name", "##Name", sigil == "@" ? "#items" : "@items" })
                    Require(!prepared.TryFilter(word, word.Length, out _), "Sigil boundary was crossed");
            }
        });

        check("prepared PostgreSQL case and name filtering agree with Complete", () =>
        {
            var postgres = catalog with { DefaultSchema = "public", Relations = [new("public", "people", false, [new("id", "int"), new("display_name", "text"), new("MixedCase", "text")])] };
            foreach (var marked in new[] { "SELECT p.di| FROM public.people p", "SELECT co| FROM public.people p", "SELECT * FROM pe|" })
            {
                var request = Request(marked) with { Dialect = "postgres" };
                var prepared = engine.Prepare(request, postgres);
                Require(prepared.CanRefilter, "PostgreSQL name site was not reusable");
                foreach (var word in new[] { "", "di", "DN", "mix", "co", "CO", "pe" })
                {
                    Require(prepared.TryFilter(word, word.Length, out var batch), "PostgreSQL prefix was rejected");
                    Equal(engine.Complete(prepared.CreateRequest(word, word.Length), postgres), batch);
                }
            }
        });

        check("prepared cancellation and invalid offsets retain engine contracts", () =>
        {
            var prepared = engine.Prepare(Request("SELECT Na| FROM dbo.Customer c"), catalog);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try { engine.Prepare(prepared.Source, catalog, cancellation.Token); throw new Exception("Prepare did not cancel"); }
            catch (OperationCanceledException) { }
            try { prepared.TryFilter("Name", 4, out _, cancellation.Token); throw new Exception("Filter did not cancel"); }
            catch (OperationCanceledException) { }
            Require(prepared.TryFilter("Name", 4, out _), "Cancellation damaged the immutable session");
            try { engine.Prepare(new CompletionRequest("SELECT", 99), catalog); throw new Exception("Invalid caret was accepted"); }
            catch (ArgumentOutOfRangeException) { }
            var surrogate = engine.Prepare(new CompletionRequest("😀", 1), catalog);
            Require(!surrogate.CanRefilter && surrogate.Initial.Items.Count == 0, "Split surrogate was reusable");
        });

        check("prepared unqualified reuse respects the grammar inspection bound", () =>
        {
            var text = new string(' ', 32_759) + "SELECT Na";
            var request = new CompletionRequest(text, text.Length);
            var prepared = engine.Prepare(request, catalog);
            Require(prepared.CanRefilter, "Site at the grammar bound was not reusable");
            Require(prepared.TryFilter("N", 1, out var batch), "Backspace inside the grammar bound was rejected");
            Equal(engine.Complete(prepared.CreateRequest("N", 1), catalog), batch);
            Require(!prepared.TryFilter("Name", 4, out _), "Extension crossed the grammar bound");
        });
    }

    private static CompletionRequest Request(string marked)
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret);
    }

    private static void Equal(CompletionBatch expected, CompletionBatch actual) => Require(expected.Items.SequenceEqual(actual.Items),
        "Prepared batch differs from Complete. Expected " + string.Join("; ", expected.Items.Select(i => $"{i.Label}={i.Edit.NewText}/{i.Score}")) +
        ". Actual " + string.Join("; ", actual.Items.Select(i => $"{i.Label}={i.Edit.NewText}/{i.Score}")));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class CatalogReadException : Exception;

    private sealed class GuardedList<T>(IReadOnlyList<T> values) : IReadOnlyList<T>
    {
        internal int Reads { get; private set; }
        internal bool RejectReads { get; set; }
        public int Count { get { Read(); return values.Count; } }
        public T this[int index] { get { Read(); return values[index]; } }
        public IEnumerator<T> GetEnumerator() { Read(); return values.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        private void Read()
        {
            if (RejectReads) throw new CatalogReadException();
            Reads++;
        }
    }
}
