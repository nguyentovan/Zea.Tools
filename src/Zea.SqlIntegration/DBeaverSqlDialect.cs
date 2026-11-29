using System.Text.RegularExpressions;
using Zea.SqlFormat.Dialects;

namespace Zea.SqlIntegration;

internal static class DBeaverSqlDialect
{
    private static readonly Regex DatabaseTypePattern = new(@"^Type:[ \t]*([^\r\n]+)", RegexOptions.Multiline);

    public static string Parse(string helpText)
    {
        var match = DatabaseTypePattern.Match(helpText);
        if (!match.Success || string.IsNullOrWhiteSpace(match.Groups[1].Value))
        {
            throw new InvalidOperationException("Tab SQL đang mở trong DBeaver không có thông tin loại cơ sở dữ liệu.");
        }

        var databaseType = match.Groups[1].Value.Trim();
        var separator = databaseType.LastIndexOf(" / ", StringComparison.Ordinal);
        var driver = databaseType;
        if (separator >= 0)
        {
            driver = databaseType[(separator + 3)..];
        }

        var selector = driver.ToLowerInvariant() switch
        {
            "sql server" or "ms sql server" or "microsoft sql server" or "azure sql server" or
            "sql server (deprecated)" or "azure sql server (deprecated)" or
            "sql server (old driver, ms)" or "sql server (old driver, jtds)" => "tsql",
            "postgresql" or "postgresql (old)" or "google cloud sql - postgresql" => "postgres",
            _ => null
        };
        if (!SqlDialectRegistry.TryResolve(selector, out var dialect) || !dialect.Formatting)
        {
            throw new InvalidOperationException($"Loại cơ sở dữ liệu DBeaver chưa được hỗ trợ: {databaseType}.");
        }
        return dialect.Name;
    }
}
