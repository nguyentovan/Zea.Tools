using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    private static async Task<int> Main(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("SqlFormatChecks --formatter <exe|dll> --report <new-file> [--fixtures <json>] [--check-selectors true|false]");
            return 0;
        }

        var results = new List<CaseResult>();
        string? reportPath = null;
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            if (args is ["--run-command", var commandFile])
                return await RunCommand(commandFile, cancellation.Token);
            var options = ReadOptions(args);
            reportPath = Path.GetFullPath(options["--report"]);
            if (File.Exists(reportPath)) throw new ArgumentException("Use a new report path.");
            var formatter = Path.GetFullPath(options["--formatter"]);
            if (!File.Exists(formatter)) throw new FileNotFoundException("Formatter not found.", formatter);
            var selectorChecks = options.TryGetValue("--check-selectors", out var checkSelectors) && bool.Parse(checkSelectors)
                ? await CheckSelectors(formatter, cancellation.Token) : 0;
            var fixturesPath = Path.GetFullPath(options.GetValueOrDefault("--fixtures") ?? Path.Combine(AppContext.BaseDirectory, "fixtures.json"));
            var fixtureBytes = await File.ReadAllBytesAsync(fixturesPath, cancellation.Token);
            var fixtures = JsonSerializer.Deserialize<FormatCase[]>(fixtureBytes, Json) ?? [];
            Validate(fixtures);
            var directory = Path.Combine(Path.GetDirectoryName(reportPath)!, Path.GetFileNameWithoutExtension(reportPath) + "-cases");
            if (Directory.Exists(directory)) throw new ArgumentException("Use a new case artifact directory.");
            Directory.CreateDirectory(directory);
            for (var index = 0; index < fixtures.Length; index++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var fixture = fixtures[index];
                var arguments = new List<string> { "--dialect", fixture.Dialect };
                if (fixture.Mode != "normal") arguments.Add("--preserve-tokens");
                if (fixture.Mode == "validate") arguments.Add("--validate");
                var initial = await Invoke(formatter, arguments, Utf8.GetBytes(fixture.Input), cancellation.Token);
                var prefix = Path.Combine(directory, index.ToString("D3"));
                await File.WriteAllBytesAsync(prefix + ".stdout", initial.Stdout);
                await File.WriteAllBytesAsync(prefix + ".stderr", initial.Stderr);
                var failure = Verify(fixture, initial);
                bool? idempotent = null;
                if (failure is null && fixture.ExpectedExitCode == 0)
                {
                    var repeated = await Invoke(formatter, arguments, initial.Stdout, cancellation.Token);
                    await File.WriteAllBytesAsync(prefix + ".repeat.stdout", repeated.Stdout);
                    await File.WriteAllBytesAsync(prefix + ".repeat.stderr", repeated.Stderr);
                    idempotent = repeated.Failure is null && repeated.ExitCode == 0 && repeated.Stderr.Length == 0 && repeated.Stdout.AsSpan().SequenceEqual(initial.Stdout);
                    if (idempotent != true) failure = "Repeated formatting changed output or failed. " + repeated.Failure;
                }
                var result = new CaseResult(fixture.Id, failure is null ? "PASS" : "FAIL", failure,
                    initial.ExitCode, initial.ElapsedMilliseconds, initial.Stdout.Length,
                    Convert.ToHexString(SHA256.HashData(initial.Stdout)), idempotent, prefix + ".stdout", prefix + ".stderr");
                results.Add(result);
                Console.WriteLine($"{result.Status} {fixture.Id}{(failure is null ? "" : ": " + failure)}");
            }
            var status = results.All(result => result.Status == "PASS") ? "PASS" : "FAIL";
            await WriteReport(reportPath, new { SchemaVersion = 1, Status = status, Formatter = formatter,
                FormatterSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(formatter))),
                Fixtures = fixturesPath, FixturesSha256 = Convert.ToHexString(SHA256.HashData(fixtureBytes)),
                SelectorChecks = selectorChecks, Cases = results, CompletedCases = results.Count, ExpectedCases = fixtures.Length,
                TimingScope = "Cold executable wall time including process launch, stdin, stdout, stderr and exit. Repeat checks are untimed validation." });
            Console.WriteLine($"{status} {results.Count} format fixtures. Report {reportPath}");
            return status == "PASS" ? 0 : 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            if (reportPath is not null && !File.Exists(reportPath))
                await WriteReport(reportPath, new { SchemaVersion = 1, Status = "FAIL", Failure = error.Message, Cases = results });
            return 1;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static Dictionary<string, string> ReadOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || args[i] is not ("--formatter" or "--report" or "--fixtures" or "--check-selectors") ||
                !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Invalid or duplicate option. Use --help.");
        }
        if (!options.ContainsKey("--formatter") || !options.ContainsKey("--report"))
            throw new ArgumentException("--formatter and --report are required.");
        return options;
    }

    private static async Task<int> CheckSelectors(string formatter, CancellationToken cancellation)
    {
        var discovery = await Invoke(formatter, ["--dialects"], [], cancellation);
        var expectedNames = Utf8.GetBytes("postgres" + Environment.NewLine + "tsql" + Environment.NewLine);
        if (discovery.Failure is not null || discovery.ExitCode != 0 || discovery.Stderr.Length != 0 ||
            !discovery.Stdout.AsSpan().SequenceEqual(expectedNames))
            throw new InvalidOperationException("--dialects must list exactly postgres then tsql.");
        var checks = 1;
        foreach (var mode in new string[][] { [], ["--preserve-tokens"], ["--preserve-tokens", "--validate"], ["--preserve-tokens", "--require-right-way"] })
        {
            foreach (var (canonical, selectors) in new (string, string[])[]
            {
                ("tsql", ["tsql", "sqlserver", "mssql", "t-sql"]),
                ("postgres", ["postgres", "postgresql", "pgsql"])
            })
            {
                var expected = await Invoke(formatter, ["--dialect", canonical, ..mode], Utf8.GetBytes("select 1,2;"), cancellation);
                if (expected.Failure is not null || expected.ExitCode != 0 || expected.Stdout.Length == 0 || expected.Stderr.Length != 0)
                    throw new InvalidOperationException("Canonical selector failed in mode " + string.Join(' ', mode));
                foreach (var selector in selectors.SelectMany(s => new[] { s, s.ToUpperInvariant() }))
                {
                    var result = await Invoke(formatter, ["--dialect", selector, ..mode], Utf8.GetBytes("select 1,2;"), cancellation);
                    if (result.Failure is not null || result.ExitCode != 0 || result.Stderr.Length != 0 ||
                        !result.Stdout.AsSpan().SequenceEqual(expected.Stdout))
                        throw new InvalidOperationException("Alias output differs for " + selector + " " + string.Join(' ', mode));
                    checks++;
                }
            }
            foreach (var selector in new[] { "", " ", " tsql", "postgres ", "mysql", "oracle", "sqlite", "ansi", "zea-unsupported" })
            {
                var result = await Invoke(formatter, ["--dialect", selector, ..mode], Utf8.GetBytes("select 1,2;"), cancellation);
                if (result.Failure is not null || result.ExitCode != 2 || result.Stdout.Length != 0 ||
                    !Utf8.GetString(result.Stderr).Contains("Unsupported SQL dialect", StringComparison.Ordinal))
                    throw new InvalidOperationException("Unsupported selector must exit 2 with empty stdout for '" + selector + "'.");
                checks++;
            }
        }
        Console.WriteLine($"PASS {checks} CLI selector checks.");
        return checks;
    }

    private static void Validate(FormatCase[] fixtures)
    {
        if (fixtures.Length == 0) throw new ArgumentException("Fixture set must not be empty.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fixture in fixtures)
        {
            if (string.IsNullOrWhiteSpace(fixture.Id) || !ids.Add(fixture.Id) ||
                fixture.Dialect is not ("tsql" or "postgres") || fixture.Mode is not ("normal" or "preserve" or "validate") ||
                fixture.Input is null || fixture.ExpectedOutput is null || fixture.ExpectedExitCode is not (0 or 1))
                throw new ArgumentException("Malformed fixture or duplicate fixture ID.");
            if (fixture.ExpectedExitCode != 0 && (string.IsNullOrEmpty(fixture.DiagnosticContains) || fixture.ExpectedOutput.Length != 0))
                throw new ArgumentException("Rejected fixtures need empty stdout and an expected diagnostic.");
            if (fixture.PreservationReason is not null && fixture.ExpectedOutput != fixture.Input)
                throw new ArgumentException("A preserve fixture must expect the exact input.");
        }
    }

    private static string? Verify(FormatCase fixture, ProcessObservation observation)
    {
        if (observation.Failure is not null) return observation.Failure;
        if (observation.ExitCode != fixture.ExpectedExitCode) return $"Expected exit {fixture.ExpectedExitCode}, got {observation.ExitCode}.";
        var expected = fixture.UsePlatformNewlines ? fixture.ExpectedOutput.Replace("\n", Environment.NewLine) : fixture.ExpectedOutput;
        if (!observation.Stdout.AsSpan().SequenceEqual(Utf8.GetBytes(expected))) return "Stdout differs from the exact UTF-8 expectation.";
        if (fixture.ExpectedExitCode == 0) return observation.Stderr.Length == 0 ? null : "Successful formatting wrote stderr.";
        return Utf8.GetString(observation.Stderr).Contains(fixture.DiagnosticContains!, StringComparison.OrdinalIgnoreCase)
            ? null : "Expected diagnostic was not written to stderr.";
    }

    private static Task<ProcessObservation> Invoke(string formatter, IReadOnlyList<string> arguments, byte[] input, CancellationToken cancellation)
    {
        var info = new ProcessStartInfo(formatter.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dotnet" : formatter)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(formatter)!
        };
        if (formatter.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(formatter);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return OwnedProcess.Invoke(info, input, TimeSpan.FromSeconds(30), cancellation);
    }

    private static async Task<int> RunCommand(string commandFile, CancellationToken cancellation)
    {
        var command = JsonSerializer.Deserialize<CommandRequest>(await File.ReadAllTextAsync(commandFile, cancellation), Json)
            ?? throw new ArgumentException("Command request is empty.");
        if (string.IsNullOrWhiteSpace(command.Id) || string.IsNullOrWhiteSpace(command.Executable) ||
            command.TimeoutSeconds is < 1 or > 3600) throw new ArgumentException("Invalid command request.");
        var paths = new[] { command.Stdout, command.Stderr, command.Result }.Select(Path.GetFullPath).ToArray();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new ArgumentException("Command artifacts require distinct paths.");
        foreach (var path in paths)
        {
            if (File.Exists(path) || Directory.Exists(path)) throw new ArgumentException("Use new command artifact paths.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        var info = new ProcessStartInfo(command.Executable)
        {
            WorkingDirectory = command.WorkingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in command.Arguments) info.ArgumentList.Add(argument);
        var started = DateTimeOffset.UtcNow;
        ProcessObservation? observed = null;
        string? failure = null;
        try
        {
            await using var stdout = new FileStream(command.Stdout, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 8192, FileOptions.Asynchronous);
            await using var stderr = new FileStream(command.Stderr, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 8192, FileOptions.Asynchronous);
            observed = await OwnedProcess.Invoke(info, [], TimeSpan.FromSeconds(command.TimeoutSeconds), cancellation, stdout, stderr);
            failure = observed.Failure;
        }
        catch (Exception error) { failure = error.Message; }
        var status = failure is null && observed?.ExitCode == 0 ? "PASS" : "FAIL";
        await WriteReport(command.Result, new { command.Id, Status = status, Reason = failure, command.Executable,
            command.Arguments, command.WorkingDirectory, StartedUtc = started, EndedUtc = DateTimeOffset.UtcNow,
            ExitCode = observed?.ExitCode, command.Stdout, command.Stderr, ProcessOwnership = "Windows kill-on-close lifetime job" });
        return status == "PASS" ? 0 : 1;
    }

    private static async Task WriteReport(string path, object report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await JsonSerializer.SerializeAsync(stream, report, Json);
    }

    private sealed record FormatCase(string Id, string Dialect, string Mode, string Input, string ExpectedOutput,
        int ExpectedExitCode = 0, string? DiagnosticContains = null, string? PreservationReason = null, bool UsePlatformNewlines = false);
    private sealed record CommandRequest(string Id, string Executable, string[] Arguments, string WorkingDirectory,
        int TimeoutSeconds, string Stdout, string Stderr, string Result);
    private sealed record CaseResult(string Id, string Status, string? Failure, int ExitCode, double ElapsedMilliseconds,
        int OutputBytes, string OutputSha256, bool? Idempotent, string StdoutPath, string StderrPath);
}
