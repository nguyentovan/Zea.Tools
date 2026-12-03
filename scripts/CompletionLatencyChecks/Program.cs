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
            ["schemaVersion"] = 2,
            ["claim"] = "Record a warmed Complete, Prepare and TryFilter baseline for one unchanged production build, separately for T-SQL and PostgreSQL.",
            ["performanceVerdict"] = "INCONCLUSIVE. There is no candidate comparison, profiled engine limiter or input-to-popup measurement.",
            ["timingScope"] = "Two monotonic timestamp reads bracket each synchronous engine API call. Request and catalog construction, validation and checksums are outside that interval.",
            ["allocationScope"] = "ApiAllocatedBytes sums current-thread allocation deltas around each API call, excluding checksums. WorkloadAllocatedBytes and process CPU cover the whole loop, including validation and checksums. Background-thread allocations are not counted.",
            ["probableLimiter"] = "Inferred from source, catalog term matching, allocation and ranking in TryFilter, plus syntax, source analysis and scope bindings in Complete and Prepare. A cold catalog also builds its term index once. The limiter is not profiled.",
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
            Require(!File.Exists(output) && !Directory.Exists(output), "Use a new result file.");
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
                HarnessSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Program).Assembly.Location))),
                ServerGC = System.Runtime.GCSettings.IsServerGC,
                GCSettings = System.Runtime.GCSettings.LatencyMode.ToString(),
                TieredCompilationOverride = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
                TieredPgoOverride = Environment.GetEnvironmentVariable("DOTNET_TieredPGO"),
                ReadyToRunOverride = Environment.GetEnvironmentVariable("DOTNET_ReadyToRun")
            };
            report["allocationAccountingControl"] = ObserveAllocationAccounting();
            var fixtures = new[] { "tsql", "postgres" }.SelectMany(dialect =>
                new[] { 72, 4096 }.Select(count => Fixture.Create(dialect, count))).ToArray();
            foreach (var fixture in fixtures) validations.Add(Validate(fixture));
            foreach (var fixture in fixtures)
            {
                if (options.ValidateOnly) continue;
                var dialect = fixture.Dialect;
                var columnCount = fixture.Columns;
                var warmup = new List<RunResult>();
                foreach (var api in Enum.GetValues<Api>())
                    Execute(fixture, api, options.WarmupCycles, "warmup", 0, warmup);
                report[$"warmup-{dialect}-{columnCount}"] = warmup;
                var pilots = new List<RunResult>();
                var cycles = new Dictionary<Api, int>();
                foreach (var api in Enum.GetValues<Api>())
                {
                    var pilot = Execute(fixture, api, 1, "pilot", 0, pilots);
                    cycles[api] = Math.Clamp((int)Math.Ceiling(options.TargetMilliseconds /
                        Math.Max(pilot.ApiMilliseconds, 0.001)), 1, options.MaximumCycles);
                }
                report[$"pilots-{dialect}-{columnCount}"] = pilots;
                var apis = Enum.GetValues<Api>();
                for (var trial = 1; trial <= options.Runs; trial++)
                {
                    foreach (var position in Enumerable.Range(0, apis.Length))
                    {
                        var api = apis[(trial - 1 + position) % apis.Length];
                        var measured = Execute(fixture, api, cycles[api], "timed", trial, results);
                        Console.WriteLine($"BASELINE {dialect} {columnCount} {api} trial {trial}/{options.Runs}, {measured.CompletedCalls} checked calls.");
                    }
                }
                foreach (var api in apis)
                {
                    var trials = results.Where(r => r.Dialect == dialect && r.Columns == columnCount && r.Api == api.ToString()).ToArray();
                    Require(trials.Length == options.Runs, "A baseline API is missing trials.");
                    var values = trials.Select(r => r.ApiMilliseconds / r.CompletedCalls).Order().ToArray();
                    var allocations = trials.Select(r => (double)r.ApiAllocatedBytes / r.CompletedCalls).Order().ToArray();
                    summaries.Add(new
                    {
                        Dialect = dialect,
                        Columns = columnCount,
                        Api = api.ToString(),
                        Runs = values.Length,
                        MillisecondsPerCallMedian = Median(values),
                        MillisecondsPerCallMinimum = values[0],
                        MillisecondsPerCallMaximum = values[^1],
                        ApiBytesPerCallMedian = Median(allocations),
                        ApiBytesPerCallMinimum = allocations[0],
                        ApiBytesPerCallMaximum = allocations[^1],
                        CompletedCalls = trials.Sum(r => r.CompletedCalls),
                        ReturnedItems = trials.Sum(r => r.ReturnedItems),
                        Meaning = api == Api.Prepare
                            ? "A fresh prepared session and initial batch, in a warmed process. This is not cold process startup."
                            : "An average API call across the fixed prefix sequence. The median is across trial averages, not individual key events."
                    });
                }
            }
            report["status"] = options.ValidateOnly ? "VALIDATION_ONLY" : "VALIDATED_BASELINE";
            report["endedUtc"] = DateTimeOffset.UtcNow;
            Write(output, report);
            Console.WriteLine(JsonSerializer.Serialize(summaries, JsonOptions));
            Console.WriteLine($"{report["status"]}. Results written to {Path.GetFullPath(output)}. Performance verdict remains INCONCLUSIVE.");
            return 0;
        }
        catch (Exception error)
        {
            report[error is OperationCanceledException ? "unexpectedCancellations" : "unexpectedErrors"] = 1;
            report["status"] = "failed";
            report["failure"] = error.ToString();
            report["endedUtc"] = DateTimeOffset.UtcNow;
            if (output.Length > 0 && !File.Exists(output) && !Directory.Exists(output)) Write(output, report);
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
            cases.Add(new { item.Word, item.Request, item.ExpectedCount, Checksum = item.Checksum.ToString("X16") });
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
            fixture.Dialect,
            fixture.Columns,
            fixture.InitialRequest,
            CatalogSha256 = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fixture.Catalog))),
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

    private static RunResult Execute(Fixture fixture, Api api, int cycles, string phase, int trial, List<RunResult> results)
    {
        var sequence = api == Api.Prepare ? fixture.Sequence[..1] : fixture.Sequence;
        var run = new RunResult
        {
            Dialect = fixture.Dialect, Columns = fixture.Columns, Api = api.ToString(), Phase = phase, Trial = trial, Cycles = cycles,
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
                    var allocatedBeforeCall = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    if (api == Api.Complete)
                    {
                        batch = Engine.Complete(item.Request, fixture.Catalog);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        run.ApiAllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeCall;
                    }
                    else if (api == Api.TryFilter)
                    {
                        var accepted = fixture.Prepared.TryFilter(item.Word, item.Word.Length, out batch);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        run.ApiAllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeCall;
                        if (!accepted) { run.RejectedCalls++; throw new InvalidOperationException("A timed prefix was rejected."); }
                    }
                    else
                    {
                        var prepared = Engine.Prepare(fixture.InitialRequest, fixture.Catalog);
                        elapsedTicks += Stopwatch.GetTimestamp() - start;
                        run.ApiAllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBeforeCall;
                        Require(prepared.CanRefilter, "A timed preparation cannot be reused.");
                        batch = prepared.Initial;
                    }
                    run.CompletedCalls++;
                    run.ReturnedItems += batch.Items.Count;
                    var batchChecksum = Checksum(batch);
                    var expected = api == Api.Prepare ? fixture.InitialChecksum : item.Checksum;
                    Require(batchChecksum == expected && batch.Items.Count == item.ExpectedCount, "A timed batch differs from its validated result.");
                    checksum = unchecked((checksum ^ batchChecksum) * Prime);
                    expectedChecksum = unchecked((expectedChecksum ^ expected) * Prime);
                }
            ValidateCompletedWork(run, checksum, expectedChecksum);
        }
        catch (OperationCanceledException) { run.CanceledCalls++; throw; }
        catch { run.Errors++; throw; }
        finally
        {
            wall.Stop();
            run.ApiMilliseconds = elapsedTicks * 1000.0 / Stopwatch.Frequency;
            run.WallMilliseconds = wall.Elapsed.TotalMilliseconds;
            run.ProcessCpuMilliseconds = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            run.WorkloadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            run.GcCollections = Enumerable.Range(0, 3).Select(i => GC.CollectionCount(i) - collections[i]).ToArray();
            run.Checksum = checksum.ToString("X16");
            run.ExpectedChecksum = expectedChecksum.ToString("X16");
            process.Dispose();
        }
        return run;
    }

    private static object ObserveAllocationAccounting()
    {
        var request = new CompletionRequest("😀", 1);
        var catalog = SqlCatalogSnapshot.Empty;
        Require(Engine.Complete(request, catalog).Items.Count == 0, "The surrogate-interior control produced edits.");
        var expectedChecksum = Checksum(CompletionBatch.Empty);
        var observation = new RunResult { Api = "Complete", Phase = "allocation-accounting-control", ExpectedCalls = 1, ExpectedItems = 0 };
        observation.AttemptedCalls++;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var actual = Engine.Complete(request, catalog);
        observation.ApiAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        observation.CompletedCalls++;
        observation.ReturnedItems = actual.Items.Count;
        var checksum = Checksum(actual);
        ValidateCompletedWork(observation, checksum, expectedChecksum);
        return new
        {
            Status = "PASS",
            Scope = "Untimed Complete surrogate-interior no-edit contract. This control is outside the performance workload and summaries.",
            observation.CompletedCalls, observation.ReturnedItems, observation.ApiAllocatedBytes,
            Checksum = checksum.ToString("X16")
        };
    }

    private static void ValidateCompletedWork(RunResult run, ulong checksum, ulong expectedChecksum)
    {
        Require(run.ExpectedCalls > 0 && run.AttemptedCalls == run.ExpectedCalls && run.CompletedCalls == run.ExpectedCalls && run.ReturnedItems == run.ExpectedItems,
            "The observed work count is incomplete.");
        Require(checksum == expectedChecksum, "The observed checksum does not match the completed work.");
        Require(run.ApiAllocatedBytes >= 0, "The API allocation counter decreased.");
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
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        JsonSerializer.Serialize(stream, report, JsonOptions);
    }

    private enum Api { Complete, TryFilter, Prepare }

    private sealed class Scenario(string word, int expectedCount, string dialect, string relation)
    {
        public string Word { get; } = word;
        public int ExpectedCount { get; } = expectedCount;
        public CompletionRequest Request { get; } = new("SELECT p." + word + " FROM " + relation + " p", 9 + word.Length, dialect);
        public ulong Checksum { get; set; }
    }

    private sealed record Fixture(string Dialect, int Columns, SqlCatalogSnapshot Catalog, PreparedCompletion Prepared,
        Scenario[] Sequence, HashSet<string> Labels, CompletionRequest InitialRequest)
    {
        public ulong InitialChecksum { get; set; }

        public static Fixture Create(string dialect, int count)
        {
            var names = new[] { "Id", "PatientId", "Name", "FamilyName", "GivenName", "BirthDate", "IsActive", "RegionId" }
                .Concat(Enumerable.Range(0, count - 8).Select(i => $"Field{i:D4}")).ToArray();
            var postgres = dialect == "postgres";
            if (postgres) names = names.Select(name => name.ToLowerInvariant()).ToArray();
            var schema = postgres ? "public" : "dbo";
            var table = postgres ? "patient" : "Patient";
            var relation = schema + "." + table;
            var columns = names.Select((name, index) => new SqlCatalogColumn(name, postgres ? "text" : "nvarchar", true, index)).ToArray();
            var catalog = new SqlCatalogSnapshot("FixtureDb", schema, postgres,
                [new(schema, table, false, columns)], [], [], SearchPath: [schema]);
            var request = new CompletionRequest("SELECT p. FROM " + relation + " p", 9, dialect);
            var words = new[] { "", "N", "Na", "Nam", "Name", "Nam", "Na", "N", "", "F", "Fa", "Fam", "Fami", "Famil", "Family", "Famil", "Fami", "Fam", "Fa", "F", "", "zzz", "zz", "z", "" };
            var sequence = words.Select(word => new Scenario(postgres ? word.ToLowerInvariant() : word, word switch
            {
                "" => count, "N" => 5, "Na" or "Nam" or "Name" => 3, "F" => count - 7,
                "Fa" or "Fam" or "Fami" or "Famil" or "Family" => 1, _ => 0
            }, dialect, relation)).ToArray();
            return new Fixture(dialect, count, catalog, Engine.Prepare(request, catalog), sequence,
                names.ToHashSet(StringComparer.Ordinal), request);
        }
    }

    private sealed record Options(string Output, int Runs, int WarmupCycles, double TargetMilliseconds, int MaximumCycles, bool ValidateOnly)
    {
        public static Options Parse(string[] args)
        {
            Require(args.Length % 2 == 0, "Supply named arguments and values.");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i += 2) values.Add(args[i], args[i + 1]);
            Require(values.Keys.All(k => k is "--output" or "--runs" or "--warmup-cycles" or "--target-ms" or "--maximum-cycles" or "--validate-only"), "Unknown argument.");
            Require(values.TryGetValue("--output", out var output) && !string.IsNullOrWhiteSpace(output), "Supply --output.");
            var runs = int.Parse(values.GetValueOrDefault("--runs", "7"));
            var warmup = int.Parse(values.GetValueOrDefault("--warmup-cycles", "3"));
            var target = double.Parse(values.GetValueOrDefault("--target-ms", "200"), System.Globalization.CultureInfo.InvariantCulture);
            var maximum = int.Parse(values.GetValueOrDefault("--maximum-cycles", "512"));
            Require(runs is >= 7 and <= 30 && warmup is >= 1 and <= 30 && target is >= 20 and <= 5000 && maximum is >= 1 and <= 10000,
                "Arguments exceed the supported measurement bounds.");
            return new Options(output!, runs, warmup, target, maximum, bool.Parse(values.GetValueOrDefault("--validate-only", "false")));
        }
    }

    private sealed class RunResult
    {
        public int Columns { get; init; }
        public string Dialect { get; init; } = "";
        public string Api { get; init; } = "";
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
        public long ApiAllocatedBytes { get; set; }
        public long WorkloadAllocatedBytes { get; set; }
        public int[] GcCollections { get; set; } = [];
        public string Checksum { get; set; } = "";
        public string ExpectedChecksum { get; set; } = "";
    }
}
