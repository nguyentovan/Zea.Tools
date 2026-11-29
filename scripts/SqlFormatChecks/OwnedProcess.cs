using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal sealed record ProcessObservation(int ExitCode, byte[] Stdout, byte[] Stderr, double ElapsedMilliseconds, string? Failure);

internal static class OwnedProcess
{
    private static readonly nint LifetimeJob = CreateLifetimeJob();

    internal static async Task<ProcessObservation> Invoke(ProcessStartInfo info, byte[] input, TimeSpan limit, CancellationToken cancellation,
        Stream? output = null, Stream? errorOutput = null)
    {
        GC.KeepAlive(LifetimeJob);
        using var process = new Process { StartInfo = info };
        using var stdout = output is null ? new MemoryStream() : null;
        using var stderr = errorOutput is null ? new MemoryStream() : null;
        using var outputCancellation = new CancellationTokenSource();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(limit);
        var timer = Stopwatch.StartNew();
        cancellation.ThrowIfCancellationRequested();
        if (!process.Start()) throw new InvalidOperationException("Could not start child process.");
        var outputTask = CopyOutput(process.StandardOutput.BaseStream, output ?? stdout!, output is null ? null : Console.OpenStandardOutput(), outputCancellation.Token);
        var errorTask = CopyOutput(process.StandardError.BaseStream, errorOutput ?? stderr!, errorOutput is null ? null : Console.OpenStandardError(), outputCancellation.Token);
        var inputTask = WriteInput(process, input, timeout.Token);
        string? failure = null;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(inputTask, outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);
        }
        catch (Exception error)
        {
            failure = cancellation.IsCancellationRequested ? "Cancelled." : timeout.IsCancellationRequested ? "Process timed out." : error.Message;
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            try
            {
                await Task.WhenAll(inputTask, outputTask, errorTask, process.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception cleanupError)
            {
                if (!outputTask.IsCompleted || !errorTask.IsCompleted)
                {
                    outputCancellation.Cancel();
                    try { await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch (Exception) { }
                    throw new InvalidOperationException("Child output pipes remained open. Remaining job processes will terminate when this helper exits.", cleanupError);
                }
                failure += " Cleanup observed: " + cleanupError.Message;
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(5000)) throw new InvalidOperationException("Child process did not exit during cleanup.");
            }
        }
        timer.Stop();
        return new ProcessObservation(process.ExitCode, stdout?.ToArray() ?? [], stderr?.ToArray() ?? [], timer.Elapsed.TotalMilliseconds, failure);
    }

    private static async Task CopyOutput(Stream source, Stream destination, Stream? console, CancellationToken cancellation)
    {
        var buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer, cancellation)) != 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, count));
            await destination.FlushAsync();
            if (console is not null)
            {
                await console.WriteAsync(buffer.AsMemory(0, count));
                await console.FlushAsync();
            }
        }
    }

    private static async Task WriteInput(Process process, byte[] input, CancellationToken cancellation)
    {
        try { await process.StandardInput.BaseStream.WriteAsync(input, cancellation); }
        finally { process.StandardInput.Close(); }
    }

    private static nint CreateLifetimeJob()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("These desktop checks require Windows process-job ownership.");
        var job = CreateJobObject(0, null);
        if (job == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        var information = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };
        if (!SetInformationJobObject(job, 9, ref information, (uint)Marshal.SizeOf<ExtendedLimits>()) ||
            !AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle))
        {
            var error = Marshal.GetLastWin32Error();
            CloseHandle(job);
            throw new Win32Exception(error);
        }
        // This job includes the reporter itself. Windows closes the handle at process exit after reports are written.
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(nint job, int informationClass, ref ExtendedLimits information, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
