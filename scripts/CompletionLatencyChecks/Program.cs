using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Zea.SqlFormat.Completion;

internal static class Program
{
    private const ulong Offset = 14695981039346656037;
    private const ulong Prime = 1099511628211;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly SqlCompletionEngine Engine = new();

    private static int Main(string[] args)
    {
        var output = "";
        var results = new List<RunResult>();
        var validations = new List<object>();
        var summaries = new List<object>();
        var report = new Dictionary<string, object?>
        {
            ["startedUtc"] = DateTimeOffset.UtcNow,
            ["claim"] = "Compare warmed engine API cost for the same prefix and backspace sequence. This does not measure key-to-popup latency.",
            ["verdict"] = "Inconclusive for overall popup latency. No profiler or UI publication measurement runs in this executable.",
            ["probableLimiter"] = "Inferred from source, sequential candidate matching, allocation and ranking in TryFilter, plus syntax and source analysis in Complete and Prepare. The limiter is not profiled.",
            ["limiterConfidence"] = "Low. Process CPU covers checksum work and runtime work as well as engine calls.",
            ["unexpectedErrors"] = 0,
            ["unexpectedCancellations"] = 0,
            ["validation"] = validations,
            ["runs"] = results,
            ["summaries"] = summaries
        };
        try
        {
            var options = Options.Parse(args);
            output = options.Output;
            report["options"] = options;
            var assembly = typeof(SqlCompletionEngine).Assembly;
            using var peStream = File.OpenRead(assembly.Location);
            using var pe = new PEReader(peStream);
            var readyToRun = pe.PEHeaders.CorHeader?.ManagedNativeHeaderDirectory.Size > 0;
            var debug = assembly.GetCustomAttribute<DebuggableAttribute>();
            Require(readyToRun, "The production engine must be published with ReadyToRun.");
            Require(debug?.IsJITOptimizerDisabled != true, "The engine optimizer is disabled.");
#if DEBUG
            throw new InvalidOperationException("Run the Release executable.");
#endif
            report["runtime"] = new
            {
                Framework = RuntimeInformation.FrameworkDescription,
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture,
                LogicalProcessors = Environment.ProcessorCount,
                Stopwatch.Frequency,
                ReadyToRun = readyToRun,
                OptimizerDisabled = debug?.IsJITOptimizerDisabled ?? false,
                EnginePath = assembly.Location,
                EngineSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))),
                TieredCompilationOverride = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
                TieredPgoOverride = Environment.GetEnvironmentVariable("DOTNET_TieredPGO"),
                ReadyToRunOverride = Environment.GetEnvironmentVariable("DOTNET_ReadyToRun")
            };
            foreach (var columnCount in new[] { 72, 4096 })
            {
                var fixture = Fixture.Create(columnCount);
                validations.Add(Validate(fixture));
                var warmup = new List<RunResult>();
                foreach (var side in Enum.GetValues<Side>())
                    Execute(fixture, side, options.WarmupCycles, "warmup", 0, warmup);
                report[$"warmup{columnCount}"] = warmup;
                var pilots = new List<RunResult>();
                var cycles = new Dictionary<Side, int>();
                foreach (var side in Enum.GetValues<Side>())
                {
                    var pilot = Execute(fixture, side, 1, "pilot", 0, pilots);
                    cycles[side] = Math.Clamp((int)Math.Ceiling(options.TargetMilliseconds /
                        Math.Max(pilot.ApiMilliseconds, 0.001)), 1, options.MaximumCycles);
                }
                report[$"pilots{columnCount}"] = pilots;
                for (var trial = 1; trial <= options.Runs; trial++)
                {
                    var pair = trial % 2 == 1
                        ? new[] { Side.FullComplete, Side.WarmFilter }
                        : new[] { Side.WarmFilter, Side.FullComplete };
                    foreach (var side in pair)
                        Execute(fixture, side, cycles[side], "timed", trial, results);
                    Execute(fixture, Side.ColdPrepare, cycles[Side.ColdPrepare], "timed", trial, results);
                }
                foreach (var side in Enum.GetValues<Side>())
                {
                    var values = results.Where(r => r.Columns == columnCount && r.Side == side.ToString())
                        .Select(r => r.ApiMilliseconds / r.CompletedCalls).Order().ToArray();
                    summaries.Add(new
                    {
                        Columns = columnCount,
                        Side = side.ToString(),
                        Runs = values.Length,
                        MillisecondsPerCallMedian = Median(values),
                        MillisecondsPerCallMinimum = values[0],
                        MillisecondsPerCallMaximum = values[^1],
                        Meaning = side == Side.ColdPrepare
                            ? "A fresh prepared session and initial batch, in a warmed process. This is not cold process startup."
                            : "An average API call across the fixed prefix sequence. The median is across trial averages, not individual key events."
                    });
                }
            }
            report["status"] = "passed";
            report["endedUtc"] = DateTimeOffset.UtcNow;
            Write(output, report);
            Console.WriteLine(JsonSerializer.Serialize(summaries, JsonOptions));
            Console.WriteLine($"PASS. Results written to {Path.GetFullPath(output)}");
            return 0;
        }
        catch (Exception error)
        {
            report[error is OperationCanceledException ? "unexpectedCancellations" : "unexpectedErrors"] = 1;
            report["status"] = "failed";
            report["failure"] = error.ToString();
            report["endedUtc"] = DateTimeOffset.UtcNow;
            if (output.Length > 0) Write(output, report);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static object Validate(Fixture fixture)
    {
        Require(fixture.Prepared.CanRefilter, "The qualified fixture cannot be refiltered.");
        Require(fixture.Prepared.Span == new CompletionSpan(9, 0), "The fixture captured an unexpected word span.");
        Equal(Engine.Complete(fixture.InitialRequest, fixture.Catalog), fixture.Prepared.Initial, "initial batch");
        Require(fixture.Prepared.Initial.Items.Count == fixture.Columns, "The initial batch lost catalog columns.");
        var cases = new List<object>();
        foreach (var item in fixture.Sequence)
        {
            var request = fixture.Prepared.CreateRequest(item.Word, item.Word.Length);
            Require(request == item.Request, "CreateRequest changed text outside the active word.");
            Require(fixture.Prepared.TryMatch(request, out var word, out var caret) &&
                word == item.Word && caret == item.Word.Length, "TryMatch rejected the independent request.");
            var expected = Engine.Complete(item.Request, fixture.Catalog);
            Require(fixture.Prepared.TryFilter(item.Word, item.Word.Length, out var actual), "TryFilter rejected a fixture prefix.");
            Equal(expected, actual, item.Word);
            Require(expected.Items.Count == item.ExpectedCount, $"Incorrect count for '{item.Word}'. Expected {item.ExpectedCount}, received {expected.Items.Count}.");
            foreach (var proposal in actual.Items)
            {
                Require(proposal.Kind == CompletionKind.Column && fixture.Labels.Contains(proposal.Label), "A nonfixture candidate entered the column batch.");
                Require(proposal.Edit.Span == new CompletionSpan(9, item.Word.Length) &&
                    proposal.Edit.ExpectedText == item.Word && proposal.Edit.NewText == proposal.Label &&
                    proposal.Edit.CaretInNewText == proposal.Label.Length, "An edit does not replace the active raw word.");
            }
            item.Checksum = Checksum(expected);
            cases.Add(new { item.Word, item.ExpectedCount, Checksum = item.Checksum.ToString("X16") });
        }
        fixture.InitialChecksum = Checksum(fixture.Prepared.Initial);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var expectedCancellations = 0;
        ExpectCanceled(() => Engine.Complete(fixture.InitialRequest, fixture.Catalog, canceled.Token));
        ExpectCanceled(() => Engine.Prepare(fixture.InitialRequest, fixture.Catalog, canceled.Token));
        ExpectCanceled(() => fixture.Prepared.TryFilter("Name", 4, out _, canceled.Token));
        Require(fixture.Prepared.TryFilter("Name", 4, out _), "Cancellation damaged the prepared session.");
        var rejected = 0;
        foreach (var word in new[] { "Name.", "Na me", "FROM" })
        {
            Require(!fixture.Prepared.TryFilter(word, word.Length, out _), "An unsafe word was refiltered.");
            rejected++;
        }
        return new
        {
            fixture.Columns,
            InitialCount = fixture.Prepared.Initial.Items.Count,
            ExactComparisons = fixture.Sequence.Length + 1,
            ExpectedCancellations = expectedCancellations,
            ExpectedRejections = rejected,
            Cases = cases
        };

        void ExpectCanceled(Action action)
        {
            try { action(); }
            catch (OperationCanceledException) { expectedCancellations++; return; }
            throw new InvalidOperationException("An already canceled operation completed.");
        }
    }

    private static RunResult Execute(Fixture fixture, Side side, int cycles, string phase, int trial, List<RunResult> results)
    {
        var sequence = side == Side.ColdPrepare ? fixture.Sequence[..1] : fixture.Sequence;
        var run = new RunResult
        {
            Columns = fixture.Columns, Side = side.ToString(), Phase = phase, Trial = trial, Cycles = cycles,
            ExpectedCalls = (long)cycles * sequence.Length,
            ExpectedItems = (long)cycles * sequence.Sum(s => s.ExpectedCount)
        };
        results.Add(run);
        var checksum = Offset;
        var expectedChecksum = Offset;
        long elapsedTicks = 0;
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var collections = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
        var wall = Stopwatch.StartNew();
        try
        {
            for (var cycle = 0; cycle < cycles; cycle++)
                foreach (var item in sequence)
                {
                    run.AttemptedCalls++;
                    CompletionBatch batch;
                    var start = Stopwatch.GetTimestamp();
                    if (side == Side.FullComplete)
                    {
                        batch = Engine.Complete(item.Request, fixture.Catalog);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                    }
                    else if (side == Side.WarmFilter)
                    {
                        var accepted = fixture.Prepared.TryFilter(item.Word, item.Word.Length, out batch);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        if (!accepted) { run.RejectedCalls++; throw new InvalidOperationException("A timed prefix was rejected."); }
                    }
                    else
                    {
                        var prepared = Engine.Prepare(fixture.InitialRequest, fixture.Catalog);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        Require(prepared.CanRefilter, "A timed preparation cannot be reused.");
                        batch = prepared.Initial;
                    }
                    run.CompletedCalls++;
                    run.ReturnedItems += batch.Items.Count;
                    var batchChecksum = Checksum(batch);
                    var expected = side == Side.ColdPrepare ? fixture.InitialChecksum : item.Checksum;
                    Require(batchChecksum == expected && batch.Items.Count == item.ExpectedCount, "A timed batch differs from its validated result.");
                    checksum = unchecked((checksum ^ batchChecksum) * Prime);
                    expectedChecksum = unchecked((expectedChecksum ^ expected) * Prime);
                }
            Require(run.CompletedCalls == run.ExpectedCalls && run.ReturnedItems == run.ExpectedItems,
                "The timed work count is incomplete.");
            Require(checksum == expectedChecksum, "The timed checksum does not match the completed work.");
        }
        catch (OperationCanceledException) { run.CanceledCalls++; throw; }
        catch { run.Errors++; throw; }
        finally
        {
            wall.Stop();
            run.ApiMilliseconds = elapsedTicks * 1000.0 / Stopwatch.Frequency;
            run.WallMilliseconds = wall.Elapsed.TotalMilliseconds;
            run.ProcessCpuMilliseconds = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            run.AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            run.GcCollections = Enumerable.Range(0, 3).Select(i => GC.CollectionCount(i) - collections[i]).ToArray();
            run.Checksum = checksum.ToString("X16");
            run.ExpectedChecksum = expectedChecksum.ToString("X16");
            process.Dispose();
        }
        return run;
    }

    private static ulong Checksum(CompletionBatch batch)
    {
        var hash = Offset;
        Mix(batch.Items.Count);
        foreach (var item in batch.Items)
        {
            Text(item.Label); Text(item.Detail); Mix((int)item.Kind); Text(item.FilterText); Mix(item.Score);
            Mix(item.Edit.Span.Start); Mix(item.Edit.Span.Length); Text(item.Edit.ExpectedText);
            Text(item.Edit.NewText); Mix(item.Edit.CaretInNewText);
        }
        return hash;
        void Mix(int value) => hash = unchecked((hash ^ (uint)value) * Prime);
        void Text(string value) { Mix(value.Length); foreach (var character in value) Mix(character); }
    }

    private static void Equal(CompletionBatch expected, CompletionBatch actual, string word) =>
        Require(expected.Items.SequenceEqual(actual.Items), $"Exact items, scores, or edits differ for '{word}'.");

    private static double Median(double[] sorted) => sorted.Length % 2 == 1
        ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Write(string output, object report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(report, JsonOptions) + Environment.NewLine);
    }

    private enum Side { FullComplete, WarmFilter, ColdPrepare }

    private sealed class Scenario(string word, int expectedCount)
    {
        public string Word { get; } = word;
        public int ExpectedCount { get; } = expectedCount;
        public CompletionRequest Request { get; } = new("SELECT p." + word + " FROM dbo.Patient p", 9 + word.Length);
        public ulong Checksum { get; set; }
    }

    private sealed record Fixture(int Columns, SqlCatalogSnapshot Catalog, PreparedCompletion Prepared,
        Scenario[] Sequence, HashSet<string> Labels, CompletionRequest InitialRequest)
    {
        public ulong InitialChecksum { get; set; }

        public static Fixture Create(int count)
        {
            var names = new[] { "Id", "PatientId", "Name", "FamilyName", "GivenName", "BirthDate", "IsActive", "RegionId" }
                .Concat(Enumerable.Range(0, count - 8).Select(i => $"Field{i:D4}")).ToArray();
            var columns = names.Select((name, index) => new SqlCatalogColumn(name, "nvarchar", true, index)).ToArray();
            var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
                [new("dbo", "Patient", false, columns)], [], []);
            var request = new CompletionRequest("SELECT p. FROM dbo.Patient p", 9);
            var words = new[] { "", "N", "Na", "Nam", "Name", "Nam", "Na", "N", "", "F", "Fa", "Fam", "Fami", "Famil", "Family", "Famil", "Fami", "Fam", "Fa", "F", "", "zzz", "zz", "z", "" };
            var sequence = words.Select(word => new Scenario(word, word switch
            {
                "" => count, "N" => 5, "Na" or "Nam" or "Name" => 3, "F" => count - 7,
                "Fa" or "Fam" or "Fami" or "Famil" or "Family" => 1, _ => 0
            })).ToArray();
            return new Fixture(count, catalog, Engine.Prepare(request, catalog), sequence,
                names.ToHashSet(StringComparer.Ordinal), request);
        }
    }

    private sealed record Options(string Output, int Runs, int WarmupCycles, double TargetMilliseconds, int MaximumCycles)
    {
        public static Options Parse(string[] args)
        {
            Require(args.Length % 2 == 0, "Supply named arguments and values.");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i += 2) values.Add(args[i], args[i + 1]);
            Require(values.Keys.All(k => k is "--output" or "--runs" or "--warmup-cycles" or "--target-ms" or "--maximum-cycles"), "Unknown argument.");
            Require(values.TryGetValue("--output", out var output) && !string.IsNullOrWhiteSpace(output), "Supply --output.");
            var runs = int.Parse(values.GetValueOrDefault("--runs", "7"));
            var warmup = int.Parse(values.GetValueOrDefault("--warmup-cycles", "3"));
            var target = double.Parse(values.GetValueOrDefault("--target-ms", "200"), System.Globalization.CultureInfo.InvariantCulture);
            var maximum = int.Parse(values.GetValueOrDefault("--maximum-cycles", "512"));
            Require(runs is >= 5 and <= 30 && warmup is >= 1 and <= 30 && target is >= 20 and <= 5000 && maximum is >= 1 and <= 10000,
                "Arguments exceed the supported measurement bounds.");
            return new Options(output!, runs, warmup, target, maximum);
        }
    }

    private sealed class RunResult
    {
        public int Columns { get; init; }
        public string Side { get; init; } = "";
        public string Phase { get; init; } = "";
        public int Trial { get; init; }
        public int Cycles { get; init; }
        public long ExpectedCalls { get; init; }
        public long AttemptedCalls { get; set; }
        public long CompletedCalls { get; set; }
        public long RejectedCalls { get; set; }
        public long CanceledCalls { get; set; }
        public long Errors { get; set; }
        public long ExpectedItems { get; init; }
        public long ReturnedItems { get; set; }
        public double ApiMilliseconds { get; set; }
        public double WallMilliseconds { get; set; }
        public double ProcessCpuMilliseconds { get; set; }
        public long AllocatedBytes { get; set; }
        public int[] GcCollections { get; set; } = [];
        public string Checksum { get; set; } = "";
        public string ExpectedChecksum { get; set; } = "";
    }
}
