using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PDFStream.NET.Workers;

/// <summary>
/// The Windows functions that start a worker process and hold it in a job object. .NET has no equivalent: a child of
/// <see cref="System.Diagnostics.Process"/> inherits every inheritable handle of the program and cannot be started
/// suspended, neither on .NET 8 nor on .NET 10, and there is no class for job objects.
/// </summary>
/// <remarks>
/// The declarations are written from the pages of the Win32 API on learn.microsoft.com. Every function here reports a
/// failure through its return value and leaves the reason in the last error. The tests check the sizes of the structures
/// in 32-bit and 64-bit processes.
/// </remarks>
internal static class WorkerNative
{
    /// <summary>CREATE_SUSPENDED: the process does not run before <see cref="ResumeThread"/>.</summary>
    internal const uint CreateSuspended = 0x00000004;

    /// <summary>CREATE_NO_WINDOW: a console program gets a console without a window, and so do the programs it starts.</summary>
    internal const uint CreateNoWindow = 0x08000000;

    /// <summary>JOB_OBJECT_LIMIT_PROCESS_MEMORY: a commit over the limit fails.</summary>
    internal const uint JobLimitProcessMemory = 0x00000100;

    /// <summary>JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION: a crash ends the process without an error dialog.</summary>
    internal const uint JobLimitDieOnUnhandledException = 0x00000400;

    /// <summary>JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK: programs started by a process of the job are not in the job.</summary>
    internal const uint JobLimitSilentBreakaway = 0x00001000;

    /// <summary>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE: the processes end with the last handle to the job.</summary>
    internal const uint JobLimitKillOnJobClose = 0x00002000;

    /// <summary>JobObjectExtendedLimitInformation, the information class of <see cref="ExtendedLimitInformation"/>.</summary>
    internal const int JobObjectExtendedLimitInformation = 9;

    /// <summary>What <see cref="ResumeThread"/> returns when it fails, (DWORD)-1.</summary>
    internal const uint ResumeFailed = uint.MaxValue;

    /// <summary>CreateJobObjectW. Without attributes the handle cannot be inherited, and without a name nobody can open the job.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", ExactSpelling = true, SetLastError = true)]
    internal static extern SafeKernelHandle CreateJobObject(IntPtr attributes, IntPtr name);

    /// <summary>SetInformationJobObject, for the limits only.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool SetInformationJobObject(SafeKernelHandle job, int informationClass, in ExtendedLimitInformation information, int length);

    /// <summary>QueryInformationJobObject, for the limits and the peak memory that comes with them.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool QueryInformationJobObject(SafeKernelHandle job, int informationClass, out ExtendedLimitInformation information, int length, IntPtr returnedLength);

    /// <summary>AssignProcessToJobObject.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool AssignProcessToJobObject(SafeKernelHandle job, SafeProcessHandle process);

    /// <summary>TerminateJobObject.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool TerminateJobObject(SafeKernelHandle job, uint exitCode);

    /// <summary>
    /// CreateProcessW. The command line is an array that ends with a null character, because Windows may write into it.
    /// </summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    internal static extern bool CreateProcess(
        string applicationName,
        [In, Out] char[] commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        bool inheritHandles,
        uint creationFlags,
        IntPtr environment,
        string currentDirectory,
        in StartupInfo startupInfo,
        out ProcessInformation processInformation);

    /// <summary>ResumeThread.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern uint ResumeThread(SafeKernelHandle thread);

    /// <summary>TerminateProcess.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    /// <summary>GetExitCodeProcess.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    /// <summary>GetNamedPipeClientProcessId.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>A handle that CloseHandle closes: of a job object or a thread.</summary>
    internal sealed class SafeKernelHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>For the marshaller, which fills in the handle.</summary>
        public SafeKernelHandle()
            : base(ownsHandle: true)
        {
        }

        /// <summary>Takes over a handle.</summary>
        internal SafeKernelHandle(IntPtr handle)
            : base(ownsHandle: true) => SetHandle(handle);

        /// <inheritdoc/>
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    /// <summary>
    /// STARTUPINFOW. The strings are never set, so they are plain pointers. The library sets only the size: with no
    /// handle inherited there are no standard handles to pass either.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInfo
    {
        /// <summary>cb.</summary>
        public int Size;

        /// <summary>lpReserved.</summary>
        public IntPtr Reserved;

        /// <summary>lpDesktop.</summary>
        public IntPtr Desktop;

        /// <summary>lpTitle.</summary>
        public IntPtr Title;

        /// <summary>dwX.</summary>
        public int X;

        /// <summary>dwY.</summary>
        public int Y;

        /// <summary>dwXSize.</summary>
        public int XSize;

        /// <summary>dwYSize.</summary>
        public int YSize;

        /// <summary>dwXCountChars.</summary>
        public int XCountChars;

        /// <summary>dwYCountChars.</summary>
        public int YCountChars;

        /// <summary>dwFillAttribute.</summary>
        public int FillAttribute;

        /// <summary>dwFlags.</summary>
        public int Flags;

        /// <summary>wShowWindow.</summary>
        public short ShowWindow;

        /// <summary>cbReserved2.</summary>
        public short Reserved2Size;

        /// <summary>lpReserved2.</summary>
        public IntPtr Reserved2;

        /// <summary>hStdInput.</summary>
        public IntPtr StandardInput;

        /// <summary>hStdOutput.</summary>
        public IntPtr StandardOutput;

        /// <summary>hStdError.</summary>
        public IntPtr StandardError;
    }

    /// <summary>PROCESS_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        /// <summary>hProcess.</summary>
        public IntPtr Process;

        /// <summary>hThread.</summary>
        public IntPtr Thread;

        /// <summary>dwProcessId.</summary>
        public int ProcessId;

        /// <summary>dwThreadId.</summary>
        public int ThreadId;
    }

    /// <summary>JOBOBJECT_BASIC_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BasicLimitInformation
    {
        /// <summary>PerProcessUserTimeLimit.</summary>
        public long PerProcessUserTimeLimit;

        /// <summary>PerJobUserTimeLimit.</summary>
        public long PerJobUserTimeLimit;

        /// <summary>LimitFlags.</summary>
        public uint LimitFlags;

        /// <summary>MinimumWorkingSetSize.</summary>
        public nuint MinimumWorkingSetSize;

        /// <summary>MaximumWorkingSetSize.</summary>
        public nuint MaximumWorkingSetSize;

        /// <summary>ActiveProcessLimit.</summary>
        public uint ActiveProcessLimit;

        /// <summary>Affinity.</summary>
        public nuint Affinity;

        /// <summary>PriorityClass.</summary>
        public uint PriorityClass;

        /// <summary>SchedulingClass.</summary>
        public uint SchedulingClass;
    }

    /// <summary>IO_COUNTERS, which Windows reserves in <see cref="ExtendedLimitInformation"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct IoCounters
    {
        /// <summary>ReadOperationCount.</summary>
        public ulong ReadOperationCount;

        /// <summary>WriteOperationCount.</summary>
        public ulong WriteOperationCount;

        /// <summary>OtherOperationCount.</summary>
        public ulong OtherOperationCount;

        /// <summary>ReadTransferCount.</summary>
        public ulong ReadTransferCount;

        /// <summary>WriteTransferCount.</summary>
        public ulong WriteTransferCount;

        /// <summary>OtherTransferCount.</summary>
        public ulong OtherTransferCount;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ExtendedLimitInformation
    {
        /// <summary>BasicLimitInformation.</summary>
        public BasicLimitInformation Basic;

        /// <summary>IoInfo.</summary>
        public IoCounters Io;

        /// <summary>ProcessMemoryLimit.</summary>
        public nuint ProcessMemoryLimit;

        /// <summary>JobMemoryLimit.</summary>
        public nuint JobMemoryLimit;

        /// <summary>PeakProcessMemoryUsed: the most any process that was ever in the job had committed.</summary>
        public nuint PeakProcessMemoryUsed;

        /// <summary>PeakJobMemoryUsed.</summary>
        public nuint PeakJobMemoryUsed;
    }
}
