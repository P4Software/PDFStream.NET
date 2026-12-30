using System.Diagnostics;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>The worker program of the tests, as an ordinary worker and in each of its bad parts.</summary>
internal static class WorkerFixture
{
    private static readonly object s_copying = new();

    /// <summary>The ordinary worker.</summary>
    public static string Path { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "PDFStream.NET.TestWorker.exe");

    /// <summary>
    /// The worker that behaves in this way: a copy of the ordinary one under another name, next to it, which tells the
    /// program its part without anything that other tests running at the same time would see.
    /// </summary>
    public static string PathOf(Behaviour behaviour)
    {
        string path = System.IO.Path.ChangeExtension(Path, $".{behaviour}.exe");
        lock (s_copying)
        {
            // A copy from an earlier build can be of another architecture or .NET version.
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(Path)))
            {
                File.Copy(Path, path, overwrite: true);
            }
        }

        return path;
    }

    /// <summary>The settings for a job in the ordinary worker, or in one of the bad ones.</summary>
    public static PrintWorkerOptions Options(Behaviour? behaviour = null, long memoryLimit = 0, TimeSpan timeout = default) =>
        new() { ExecutablePath = behaviour is { } bad ? PathOf(bad) : Path, MemoryLimitBytes = memoryLimit, Timeout = timeout };

    /// <summary>Ends a worker process from outside, and waits until it is gone.</summary>
    public static void Kill(int id)
    {
        using var process = Process.GetProcessById(id);
        process.Kill();
        process.WaitForExit();
    }
}

/// <summary>
/// Watches the worker processes of one test. It opens each one before it runs, so that its end can be checked afterwards
/// without its number having been given to another process in the meantime.
/// </summary>
internal sealed class WorkerWatch : IDisposable
{
    private readonly List<Process> _processes = [];

    public WorkerWatch(WorkerTiming? timing = null)
    {
        Timing = (timing ?? WorkerTiming.Default) with
        {
            Created = (id, channel) =>
            {
                var process = Process.GetProcessById(id);
                _ = process.SafeHandle;
                _processes.Add(process);
                timing?.Created?.Invoke(id, channel);
            },
        };
    }

    /// <summary>The time limits to print with; they are what makes this object see the processes.</summary>
    public WorkerTiming Timing { get; }

    /// <summary>The only process that was started.</summary>
    public Process Process => Assert.Single(_processes);

    /// <summary>Checks that one worker was started and is gone.</summary>
    public void AssertGone() => Assert.True(Process.HasExited, "The worker process is still there after the call returned.");

    public void Dispose() => _processes.ForEach(process => process.Dispose());
}
