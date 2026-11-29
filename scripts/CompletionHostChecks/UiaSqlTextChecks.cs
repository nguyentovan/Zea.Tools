using Zea.SqlIntegration.Completion;

internal static class UiaSqlTextChecks
{
    internal static void Run()
    {
        Equal("", new("1 ", "1 ", "", true), "A collapsed native range has no SQL text.");
        Equal("sel", new("1 sel", "1 ", "sel"), "A single-line SSMS range excludes its gutter.");
        Equal("1 sel", new("1 sel", "1 ", "1 sel"), "Native SQL beginning with digits retains those digits.");
        Equal("1", new("1 1", "1 ", "1"), "The first numeric SQL character survives its gutter.");
        Equal("sel", new("27 sel", "27 ", "sel"), "Later lines remove only their observed gutter.");
        Equal("1 sel", new("1 1 sel", "1 ", "1 sel"), "The observed decoration is removed once.");
        const string multiline = "1 sel\r\n\r\nSELECT N'😀';\r\nsel";
        Equal(multiline, new(multiline, "1 ", multiline), "A clean multiline range preserves SQL, CRLF, and Unicode.");
        Equal("😀", new("5 😀", "5 ", "😀"), "Projected SQL retains UTF-16 surrogate pairs.");
        Equal("\r\n", new("2 ", "2 ", "\r\n"), "A blank line recovers an exactly matched CRLF.");
        Equal("\n", new("2 ", "2 ", "\n"), "A blank line recovers an exactly matched LF.");
        Equal("\r", new("2 ", "2 ", "\r"), "A blank line recovers an exactly matched CR.");
        Equal("\r\n", new("", "", "\r\n"), "A noncollapsed empty response still requires native newline proof.");
        Rejected(new("1 sel", "", "sel"), "A guessed numeric prefix must not be stripped.");
        Rejected(new("12 sel", "1 ", "sel"), "Decoration removal requires an ordinal prefix match.");
        Rejected(new("1 ", "1 ", ""), "A noncollapsed range cannot become empty SQL.");
        Rejected(new(null, null, "sel"), "A missing provider response must not become empty SQL.");
        Rejected(new("sel", "", "sel", NativeBoundsMatch: false), "A textual match outside the native range is rejected.");
        Rejected(new("2 ", "2 ", "\r\n", NewlinesShareBounds: true), "Ambiguous native newline representations are rejected.");
        Require(UiaSqlText.Read(false, () => "1 sel", () => throw new InvalidOperationException("Raw native SQL needs no decoration read."),
            candidate => candidate == "1 sel") == "1 sel", "An exact raw match does not inspect a decoration.");
        Console.WriteLine("UIA SQL text projection checks: 19/19 passed.");
    }

    private static void Equal(string expected, NativeRangeFixture fixture, string message) =>
        Require(Read(fixture) == expected, message);

    private static void Rejected(NativeRangeFixture fixture, string message)
    {
        try
        {
            Read(fixture);
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private static string Read(NativeRangeFixture fixture) => UiaSqlText.Read(fixture.Collapsed,
        () => fixture.RawText, () => fixture.StartText,
        candidate => fixture.NativeBoundsMatch &&
            (candidate == fixture.NativeText || fixture.NewlinesShareBounds && candidate is "\r\n" or "\n" or "\r"));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record NativeRangeFixture(string? RawText, string? StartText, string NativeText,
        bool Collapsed = false, bool NativeBoundsMatch = true, bool NewlinesShareBounds = false);
}
