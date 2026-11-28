namespace Zea.SqlIntegration.Completion;

internal static class UiaSqlText
{
    internal static string Read(bool isCollapsed, Func<string?> readRawText,
        Func<string?> readStartText, Func<string, bool> coversNativeRange)
    {
        if (isCollapsed)
        {
            return "";
        }

        var rawText = readRawText();
        if (!string.IsNullOrEmpty(rawText) && coversNativeRange(rawText))
        {
            return rawText;
        }

        var decoration = readStartText();
        if (!string.IsNullOrEmpty(decoration) && rawText is not null &&
            rawText.Length > decoration.Length && rawText.StartsWith(decoration, StringComparison.Ordinal))
        {
            var sqlText = rawText[decoration.Length..];
            if (coversNativeRange(sqlText))
            {
                return sqlText;
            }
        }

        string? newlineText = null;
        foreach (var candidate in new[] { "\r\n", "\n", "\r" })
        {
            if (!coversNativeRange(candidate))
            {
                continue;
            }

            if (newlineText is not null)
            {
                throw new NotSupportedException("The UI Automation provider exposed ambiguous newline text.");
            }

            newlineText = candidate;
        }

        return newlineText ?? throw new NotSupportedException("The UI Automation provider did not expose exact SQL range text.");
    }
}
