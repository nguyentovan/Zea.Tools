namespace Zea.SqlIntegration.Completion;

public static class EditorConnectionHints
{
    public static string? SsmsPrincipal(string title, string database)
        => ReadSsmsConnection(title, database)?.Principal;

    public static string? SsmsServer(string title, string database)
        => ReadSsmsConnection(title, database)?.Server;

    private static (string Server, string Principal)? ReadSsmsConnection(string title, string database)
    {
        if (string.IsNullOrWhiteSpace(database)) return null;
        var marker = "." + database + " (";
        (string Server, string Principal)? result = null;
        var offset = 0;
        while ((offset = title.IndexOf(marker, offset, StringComparison.Ordinal)) >= 0)
        {
            var delimiter = title.LastIndexOf(" - ", offset, StringComparison.Ordinal);
            var principalStart = offset + marker.Length;
            var principalEnd = title.IndexOf(" (", principalStart, StringComparison.Ordinal);
            var spidEnd = principalEnd < 0 ? -1 : title.IndexOf(')', principalEnd + 2);
            if (delimiter >= 0 && principalEnd > principalStart && spidEnd > principalEnd + 2 &&
                spidEnd + 1 < title.Length && title[spidEnd + 1] == ')' &&
                title.AsSpan(principalEnd + 2, spidEnd - principalEnd - 2).IndexOfAnyExceptInRange('0', '9') < 0)
            {
                var server = title[(delimiter + 3)..offset];
                var principal = title[principalStart..principalEnd];
                var tail = title[(spidEnd + 2)..];
                if (tail.StartsWith('*')) tail = tail[1..];
                if (server.Length != 0 && server == server.Trim() && !server.Contains("...") &&
                    !server.Contains(" - ") && !server.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) &&
                    (tail.Length == 0 || tail == " - Microsoft SQL Server Management Studio" ||
                     tail == " - Microsoft SQL Server Management Studio (Administrator)"))
                    result = (server, principal);
            }
            offset += marker.Length;
        }
        return result;
    }
}
