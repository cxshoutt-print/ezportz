// Windows PowerShell 5.1 / .NET Framework compatible. This helper applies no
// CPU or memory limits. A private kill-on-close job owns every normal child
// created by the suspended compiler/test process before that process runs.
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VictoryBucketVerification
{
    public sealed class OwnedNativeProcess : IDisposable
    {
        private IntPtr job;
        private IntPtr process;
        public readonly int ProcessId;
        public readonly long CreationFileTime;
        public readonly string Program;
        private const uint WAIT_OBJECT_0 = 0;
        private const uint WAIT_TIMEOUT = 258;
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        private OwnedNativeProcess(IntPtr ownedJob, IntPtr ownedProcess,
            int pid, long creation, string program)
        {
            job = ownedJob; process = ownedProcess;
            ProcessId = pid; CreationFileTime = creation; Program = program;
        }

        public static OwnedNativeProcess Launch(string program, string arguments,
            string workingDirectory, string stdout, string stderr)
        {
            if (!Path.IsPathRooted(program) || !File.Exists(program))
                throw new ArgumentException("An existing absolute executable path is required.");
            IntPtr ownedJob = IntPtr.Zero, ownedProcess = IntPtr.Zero;
            IntPtr thread = IntPtr.Zero, output = IntPtr.Zero, error = IntPtr.Zero;
            IntPtr input = IntPtr.Zero;
            bool transferred = false;
            try
            {
                ownedJob = CreateJobObjectW(IntPtr.Zero, null);
                RequireHandle(ownedJob, "CreateJobObject");
                JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(limits, buffer, false);
                    if (!SetInformationJobObject(ownedJob, 9, buffer, (uint)size))
                        throw Error("SetInformationJobObject");
                }
                finally { Marshal.FreeHGlobal(buffer); }
                SECURITY_ATTRIBUTES security = new SECURITY_ATTRIBUTES();
                security.Length = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES));
                security.InheritHandle = 1;
                output = CreateFileW(stdout, 0x40000000, 7, ref security, 1, 0x80, IntPtr.Zero);
                RequireHandle(output, "Create stdout exclusively");
                error = CreateFileW(stderr, 0x40000000, 7, ref security, 1, 0x80, IntPtr.Zero);
                RequireHandle(error, "Create stderr exclusively");
                input = CreateFileW("NUL", 0x80000000, 3, ref security, 3, 0x80, IntPtr.Zero);
                RequireHandle(input, "Open NUL stdin");
                STARTUPINFO startup = new STARTUPINFO();
                startup.Size = Marshal.SizeOf(typeof(STARTUPINFO));
                startup.Flags = 0x100; // STARTF_USESTDHANDLES
                startup.StdInput = input; startup.StdOutput = output; startup.StdError = error;
                PROCESS_INFORMATION information;
                StringBuilder commandLine = new StringBuilder("\"" + program + "\" " + arguments);
                if (!CreateProcessW(program, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                    CREATE_SUSPENDED | CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS,
                    IntPtr.Zero, workingDirectory, ref startup, out information))
                    throw Error("CreateProcess suspended");
                ownedProcess = information.Process; thread = information.Thread;
                if (!AssignProcessToJobObject(ownedJob, ownedProcess))
                    throw Error("Assign suspended process to private job");
                long creation, exited, kernel, user;
                if (!GetProcessTimes(ownedProcess, out creation, out exited, out kernel, out user))
                    throw Error("Get retained process creation time");
                OwnedNativeProcess result = new OwnedNativeProcess(ownedJob, ownedProcess,
                    checked((int)information.ProcessId), creation, program);
                if (ResumeThread(thread) == UInt32.MaxValue)
                    throw Error("Resume assigned process");
                transferred = true;
                return result;
            }
            finally
            {
                Close(ref input); Close(ref output); Close(ref error); Close(ref thread);
                if (!transferred)
                {
                    // Assignment failure never falls back to an unowned launch.
                    if (ownedJob != IntPtr.Zero) TerminateJobObject(ownedJob, 125);
                    if (ownedProcess != IntPtr.Zero)
                    {
                        TerminateProcess(ownedProcess, 125);
                        WaitForSingleObject(ownedProcess, 30000);
                    }
                    Close(ref ownedProcess); Close(ref ownedJob);
                }
            }
        }

        public uint ActiveProcesses
        {
            get
            {
                RequireOpen();
                JOBOBJECT_BASIC_ACCOUNTING_INFORMATION value;
                if (!QueryInformationJobObject(job, 1, out value,
                    (uint)Marshal.SizeOf(typeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION)), IntPtr.Zero))
                    throw Error("Query owned job accounting");
                return value.ActiveProcesses;
            }
        }

        public bool WaitForExit(int milliseconds)
        {
            RequireOpen();
            if (milliseconds < 0) throw new ArgumentOutOfRangeException("milliseconds");
            uint value = WaitForSingleObject(process, (uint)milliseconds);
            if (value == WAIT_OBJECT_0) return true;
            if (value == WAIT_TIMEOUT) return false;
            throw Error("Wait on retained process handle");
        }

        public uint ExitCode
        {
            get
            {
                if (!WaitForExit(0)) throw new InvalidOperationException("Owned root process has not exited.");
                uint code;
                if (!GetExitCodeProcess(process, out code)) throw Error("Get retained process exit code");
                return code;
            }
        }

        public void Terminate(uint exitCode)
        {
            RequireOpen();
            if (!TerminateJobObject(job, exitCode)) throw Error("Terminate private owned job");
        }

        public void Dispose()
        {
            if (job == IntPtr.Zero) return;
            // Callers must preserve this empty-job proof before restoring files.
            // Abrupt supervisor termination still closes the private job handle
            // and kills children, but cannot itself restore the source lease.
            if (ActiveProcesses != 0)
                throw new InvalidOperationException("Refusing to dispose an undrained owned job.");
            Close(ref process); Close(ref job);
        }

        private void RequireOpen()
        {
            if (job == IntPtr.Zero || process == IntPtr.Zero)
                throw new ObjectDisposedException("OwnedNativeProcess");
        }
        private static Win32Exception Error(string operation)
        {
            return new Win32Exception(Marshal.GetLastWin32Error(), operation);
        }
        private static void RequireHandle(IntPtr handle, string operation)
        {
            if (handle == IntPtr.Zero || handle == InvalidHandle) throw Error(operation);
        }
        private static void Close(ref IntPtr handle)
        {
            if (handle != IntPtr.Zero && handle != InvalidHandle) CloseHandle(handle);
            handle = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        { public int Length; public IntPtr Descriptor; public int InheritHandle; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int Size; public string Reserved; public string Desktop; public string Title;
            public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
            public ushort ShowWindow, Reserved2; public IntPtr Reserved2Pointer;
            public IntPtr StdInput, StdOutput, StdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit; public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
        {
            public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
            public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int informationClass, IntPtr information, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int informationClass, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION information, uint length, IntPtr returnedLength);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string filename, uint access, uint share, ref SECURITY_ATTRIBUTES attributes, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION information);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
