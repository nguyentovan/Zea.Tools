using System.Text.RegularExpressions;

namespace Zea.SqlIntegration.Completion;

public sealed record DBeaverConnectionContext(string? Database, string? Schema, string? Host = null, int? Port = null)
{
    public static DBeaverConnectionContext Parse(string helpText)
    {
        var url = Read(helpText, "URL");
        Uri? endpoint = null;
        if (url?.StartsWith("jdbc:postgresql://", StringComparison.OrdinalIgnoreCase) == true)
            Uri.TryCreate(url[5..], UriKind.Absolute, out endpoint);
        return new(Read(helpText, "Database"), Read(helpText, "Schema"), endpoint?.Host,
            endpoint is null ? null : endpoint.IsDefaultPort ? 5432 : endpoint.Port);
    }

    private static string? Read(string helpText, string label)
    {
        var match = Regex.Match(helpText, @"(?:^|\r?\n)" + label + @":[ \t]*([^\r\n]+)");
        return match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value) ? match.Groups[1].Value.Trim() : null;
    }
}
