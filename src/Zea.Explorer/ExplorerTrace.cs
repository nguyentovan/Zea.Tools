using System.Diagnostics;
using System.Threading.Channels;

namespace Zea.Explorer;

public static class ExplorerTrace
{
    private static readonly Channel<string> Entries = Channel.CreateBounded<string>(new BoundedChannelOptions(512)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });

    private static readonly Task Writer = Task.Run(WriteLog);

    public static void Log(string message)
    {
        var entry = $"{DateTimeOffset.Now:O} tick={Environment.TickCount64} {message}";
        Entries.Writer.TryWrite(entry);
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
            var path = Path.Combine(directory, $"explorer-debug-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");
            await using var writer = new StreamWriter(path);
            writer.AutoFlush = true;
            await foreach (var entry in Entries.Reader.ReadAllAsync())
            {
                Debug.WriteLine(entry, "Zea.Tweakr.Explorer");
                await writer.WriteLineAsync(entry);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Could not write Explorer trace: {exception.Message}", "Zea.Tweakr.Explorer");
        }
    }
}
