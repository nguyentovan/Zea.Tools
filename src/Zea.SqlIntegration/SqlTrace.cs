using System.Diagnostics;
using System.Threading.Channels;

namespace Zea.SqlIntegration;

public static class SqlTrace
{
    private static readonly Channel<string> Entries = Channel.CreateBounded<string>(new BoundedChannelOptions(512)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });
    private static readonly Task Writer = Task.Run(WriteLog);

    public static void Log(string message)
    {
        Entries.Writer.TryWrite($"{DateTimeOffset.Now:O} tick={Environment.TickCount64} {message}");
    }

    public static void Complete()
    {
        Entries.Writer.TryComplete();
        Writer.Wait(TimeSpan.FromMilliseconds(300));
    }

    private static async Task WriteLog()
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Zea.Tweakr", "Logs");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"sql-debug-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");
            await using var writer = new StreamWriter(path);
            writer.AutoFlush = true;
            await foreach (var entry in Entries.Reader.ReadAllAsync())
            {
                Debug.WriteLine(entry, "Zea.Tweakr.Sql");
                await writer.WriteLineAsync(entry);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Could not write SQL trace: {exception.Message}", "Zea.Tweakr.Sql");
        }
    }
}
