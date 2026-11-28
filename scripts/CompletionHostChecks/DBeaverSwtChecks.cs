using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;

internal static class DBeaverSwtChecks
{
    internal static void Run()
    {
        Require(DBeaverSwtTextDocument.TrySelection(0, 0, 0, -1, -1, out var empty) && empty == new CompletionSpan(0, 0),
            "An empty editor has an exact collapsed selection.");
        const string text = "select '😀'\r\nfrom example";
        Require(DBeaverSwtTextDocument.TrySelection(text.Length, text.Length, 0, 0, 0, out var end) &&
            end == new CompletionSpan(text.Length, 0), "Caret offsets preserve UTF-16 and CRLF units.");
        Require(DBeaverSwtTextDocument.TrySelection(20, 4, 1, 4, 12, out var forward) && forward == new CompletionSpan(4, 8),
            "The caret may be at the start of a selection.");
        Require(DBeaverSwtTextDocument.TrySelection(20, 12, 1, 12, 4, out var reverse) && reverse == forward,
            "Reversed selection endpoints preserve the selected text span.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 7, 1, 4, 12, out _),
            "A caret inside a selected range is ambiguous.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 4, 2, 4, 12, out _),
            "Multiple or rectangular selections are unsupported.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 21, 0, 0, 0, out _),
            "A caret outside the document must be rejected.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 4, 1, -1, 4, out _),
            "Missing selection endpoints must be rejected.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 4, 1, 4, 21, out _),
            "Selection endpoints outside the document must be rejected.");
        Require(!DBeaverSwtTextDocument.TrySelection(20, 4, 1, 4, 4, out _),
            "A provider reporting a selected range with no selected text is inconsistent.");
        Require(DBeaverSwtTextDocument.RectangleFromCorners(-1500, -200, -1498, -174) == new CaretBounds(-1500, -200, 2, 26),
            "Caret coordinates preserve monitors left of or above the primary monitor.");
        Require(DBeaverSwtTextDocument.RectangleFromCorners(1803, 188, 1803, 214) == new CaretBounds(1803, 188, 1, 26),
            "A collapsed caret still has a usable popup anchor width.");
        Require(DBeaverSwtTextDocument.RectangleFromCorners(20, 30, 19, 56) is null &&
            DBeaverSwtTextDocument.RectangleFromCorners(20, 30, 21, 30) is null,
            "Invalid caret rectangles must not position a popup.");
        Require(DBeaverSwtTextDocument.RectangleFromCorners(int.MinValue, 0, int.MaxValue, 26) is null,
            "An overflowing caret rectangle must be rejected.");
        Console.WriteLine("DBeaver SWT selection and caret checks: 14/14 passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
