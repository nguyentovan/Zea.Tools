using Zea.SqlIntegration;
using Zea.SqlIntegration.Completion;

if (args.Length != 1 || args[0] != "--restore")
{
    Console.Error.WriteLine("Usage: BackgroundProbe --restore");
    return 2;
}

using var instance = new Mutex(true, @"Local\Zea.Tweakr", out var firstInstance);
if (!firstInstance)
{
    Console.Error.WriteLine("Stop Zea.Tweakr before running a host restoration probe.");
    return 3;
}

using var host = new SqlCompletionHost();
try
{
    var restored = await host.RestoreNativeCompletionAsync();

    Console.WriteLine(restored ? "PASS. Restoration was verified by the product host." : "FAIL. Restoration was not verified. The lease remains for recovery.");
    return restored ? 0 : 1;
}
finally
{
    SqlTrace.Complete();
}
