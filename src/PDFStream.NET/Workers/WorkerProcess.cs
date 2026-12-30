using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Workers;

/// <summary>
/// One worker process in a job object of its own. It never runs without its limits, and it never outlives this object:
/// Windows ends it with the last handle to the job, also when the program that started it crashes.
/// </summary>
internal sealed class WorkerProcess : IDisposable
{
    /// <summary>
    /// What the job does besides limiting the memory. The programs a worker starts leave the job: in a 32-bit worker on
    /// 64-bit Windows, printing can start splwow64.exe, which the other 32-bit programs of the session then print through
    /// as well, so it must neither end with this worker nor count as limited by it.
    /// </summary>
    private const uint JobLimits = WorkerNative.JobLimitKillOnJobClose | WorkerNative.JobLimitDieOnUnhandledException | WorkerNative.JobLimitSilentBreakaway;

    /// <summary>The exit code of a worker that was ended from here.</summary>
    private const uint EndedByParent = 1;

    /// <summary>
    /// How long to wait for a process that was ended to be gone. It takes some milliseconds, unless a driver holds the
    /// process inside Windows; a print call must return all the same then.
    /// </summary>
    private static readonly TimeSpan GoneLimit = TimeSpan.FromSeconds(10);

    private readonly WorkerNative.SafeKernelHandle _job;
    private readonly SafeProcessHandle _process;
    private readonly JobReport? _report;

    private WorkerProcess(WorkerNative.SafeKernelHandle job, SafeProcessHandle process, int id, JobReport? report)
    {
        _report = report;
        _job = job;
        _process = process;
        Id = id;
        Exited = new ProcessWaitHandle(process);
    }

    /// <summary>The process id.</summary>
    public int Id { get; }

    /// <summary>Is signalled when the process has ended.</summary>
    public WaitHandle Exited { get; }

    /// <summary>The exit code, or <see langword="null"/> while the process runs.</summary>
    public uint? ExitCode
    {
        get
        {
            if (!Exited.WaitOne(0))
            {
                return null;
            }

            if (WorkerNative.GetExitCodeProcess(_process, out uint exitCode))
            {
                return exitCode;
            }

            _report?.WindowsCallFailed(new WindowsCallFailure(nameof(WorkerNative.GetExitCodeProcess), Marshal.GetLastPInvokeError()));
            return null;
        }
    }

    /// <summary>
    /// The most memory the process had committed, in bytes, or <see langword="null"/> when Windows does not say. The programs
    /// it started are not counted, because they are not in the job.
    /// </summary>
    public long? PeakMemory
    {
        get
        {
            if (_job.IsClosed)
            {
                return null;
            }

            if (WorkerNative.QueryInformationJobObject(_job, WorkerNative.JobObjectExtendedLimitInformation, out WorkerNative.ExtendedLimitInformation information, Marshal.SizeOf<WorkerNative.ExtendedLimitInformation>(), IntPtr.Zero))
            {
                return (long)Math.Min(information.PeakProcessMemoryUsed, (ulong)long.MaxValue);
            }

            _report?.WindowsCallFailed(new WindowsCallFailure(nameof(WorkerNative.QueryInformationJobObject), Marshal.GetLastPInvokeError()));
            return null;
        }
    }

    /// <summary>
    /// Starts a program suspended, puts it into a new job object and only then lets it run. When any of these steps fails,
    /// nothing is left running.
    /// </summary>
    /// <param name="command">The program.</param>
    /// <param name="channel">The name of the channel it has to connect to.</param>
    /// <param name="memoryLimit">The most memory it may commit, in bytes; 0 means no limit.</param>
    /// <param name="created">Called with the process id and the channel while the process is still suspended and in no job (for tests).</param>
    /// <param name="report">The report of the job, or <see langword="null"/>.</param>
    /// <param name="failure">The Windows function that failed, when the result is <see langword="null"/>.</param>
    /// <returns>The running process, or <see langword="null"/>.</returns>
    public static WorkerProcess? Start(WorkerCommand command, string channel, long memoryLimit, Action<int, string>? created, JobReport? report, out WindowsCallFailure failure)
    {
        WorkerNative.SafeKernelHandle job = WorkerNative.CreateJobObject(IntPtr.Zero, IntPtr.Zero);
        SafeProcessHandle? process = null;
        WorkerProcess? worker = null;
        try
        {
            if (job.IsInvalid)
            {
                failure = new WindowsCallFailure(nameof(WorkerNative.CreateJobObject), Marshal.GetLastPInvokeError());
                return null;
            }

            WorkerNative.ExtendedLimitInformation limits = default;
            limits.Basic.LimitFlags = JobLimits;
            if (memoryLimit > 0)
            {
                // A 32-bit process cannot state a limit of 4 GB or more; it then sets the highest one it can.
                limits.Basic.LimitFlags |= WorkerNative.JobLimitProcessMemory;
                limits.ProcessMemoryLimit = (nuint)Math.Min((ulong)memoryLimit, nuint.MaxValue);
            }

            if (!WorkerNative.SetInformationJobObject(job, WorkerNative.JobObjectExtendedLimitInformation, limits, Marshal.SizeOf<WorkerNative.ExtendedLimitInformation>()))
            {
                failure = new WindowsCallFailure(nameof(WorkerNative.SetInformationJobObject), Marshal.GetLastPInvokeError());
                return null;
            }

            var startup = new WorkerNative.StartupInfo { Size = Marshal.SizeOf<WorkerNative.StartupInfo>() };
            if (!WorkerNative.CreateProcess(
                command.Executable,
                (command.CommandLine(channel) + '\0').ToCharArray(),
                IntPtr.Zero,
                IntPtr.Zero,
                inheritHandles: false,
                WorkerNative.CreateSuspended | WorkerNative.CreateNoWindow,
                IntPtr.Zero,
                Environment.SystemDirectory,
                startup,
                out WorkerNative.ProcessInformation information))
            {
                failure = new WindowsCallFailure(nameof(WorkerNative.CreateProcess), Marshal.GetLastPInvokeError());
                return null;
            }

            process = new SafeProcessHandle(information.Process, ownsHandle: true);
            using var thread = new WorkerNative.SafeKernelHandle(information.Thread);
            created?.Invoke(information.ProcessId, channel);
            if (!WorkerNative.AssignProcessToJobObject(job, process))
            {
                failure = new WindowsCallFailure(nameof(WorkerNative.AssignProcessToJobObject), Marshal.GetLastPInvokeError());
                return null;
            }

            if (WorkerNative.ResumeThread(thread) == WorkerNative.ResumeFailed)
            {
                failure = new WindowsCallFailure(nameof(WorkerNative.ResumeThread), Marshal.GetLastPInvokeError());
                return null;
            }

            worker = new WorkerProcess(job, process, information.ProcessId, report);
            failure = default;
            return worker;
        }
        finally
        {
            if (worker is null)
            {
                if (process is not null)
                {
                    // It may not be in the job, so it is ended by itself.
                    WorkerNative.TerminateProcess(process, EndedByParent);
                    using (var exited = new ProcessWaitHandle(process))
                    {
                        exited.WaitOne(GoneLimit);
                    }

                    process.Dispose();
                }

                job.Dispose();
            }
        }
    }

    /// <summary>Ends the process, if it still runs, and waits until it is gone.</summary>
    public void End()
    {
        if (!Exited.WaitOne(0))
        {
            if (!WorkerNative.TerminateJobObject(_job, EndedByParent))
            {
                _report?.WindowsCallFailed(new WindowsCallFailure(nameof(WorkerNative.TerminateJobObject), Marshal.GetLastPInvokeError()));

                // Closing the job ends the process as well.
                _job.Dispose();
            }

            Exited.WaitOne(GoneLimit);
        }
    }

    /// <summary>Ends the process and closes its handles.</summary>
    public void Dispose()
    {
        End();
        _job.Dispose();
        Exited.Dispose();
        _process.Dispose();
    }

    /// <summary>Lets a process handle be waited for together with other wait handles. It does not own the handle.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeProcessHandle process) =>
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
    }
}
