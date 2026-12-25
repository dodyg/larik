using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Larik.Scripting.Hosting;

/// <summary>
/// A worker in a Windows AppContainer without capabilities, so with no network and no access to the
/// writer's files, inside a job that limits its memory, forbids child processes and ends it with its
/// host. There is no unrestricted fallback: where this cannot be set up, scripts do not run.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class SandboxedProcess : IDisposable
{
    private const string Container = "dev.larik.script-worker";

    private readonly SafeFileHandle job;
    private readonly SafeProcessHandle process;

    public StreamWriter Input { get; }

    public StreamReader Output { get; }

    private SandboxedProcess(SafeFileHandle job, SafeProcessHandle process, StreamWriter input, StreamReader output)
    {
        this.job = job;
        this.process = process;
        Input = input;
        Output = output;
    }

    public static unsafe SandboxedProcess Start(string executable, IReadOnlyList<string> arguments, long memoryLimit)
    {
        Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(Container, out var sid));
        nint attributes = 0;
        try
        {
            Prepare(Path.GetDirectoryName(Path.GetFullPath(executable))!, new SecurityIdentifier(sid));

            var inherit = new SECURITY_ATTRIBUTES { Length = sizeof(SECURITY_ATTRIBUTES), InheritHandle = 1 };
            Check(CreatePipe(out var childIn, out var hostIn, &inherit, 0));
            Check(CreatePipe(out var hostOut, out var childOut, &inherit, 0));
            Check(SetHandleInformation(hostIn, 1, 0));
            Check(SetHandleInformation(hostOut, 1, 0));

            nint size = 0;
            InitializeProcThreadAttributeList(0, 2, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            Check(InitializeProcThreadAttributeList(attributes, 2, 0, ref size));

            var capabilities = new SECURITY_CAPABILITIES { AppContainerSid = sid };
            Check(UpdateProcThreadAttribute(attributes, 0, 0x00020009, &capabilities, sizeof(SECURITY_CAPABILITIES), 0, 0));
            var handles = stackalloc nint[] { childIn.DangerousGetHandle(), childOut.DangerousGetHandle() };
            Check(UpdateProcThreadAttribute(attributes, 0, 0x00020002, handles, 2 * sizeof(nint), 0, 0));

            var startup = new STARTUPINFOEX
            {
                StartupInfo = new STARTUPINFO
                {
                    Size = sizeof(STARTUPINFOEX),
                    Flags = 0x100,
                    StdInput = handles[0],
                    StdOutput = handles[1],
                    StdError = handles[1],
                },
                AttributeList = attributes,
            };
            var command = new StringBuilder().Append('"').Append(executable).Append('"');
            foreach (var argument in arguments)
            {
                command.Append(" \"").Append(argument.Replace("\"", "\\\"")).Append('"');
            }

            var line = (command.ToString() + '\0').ToCharArray();
            PROCESS_INFORMATION created;
            fixed (char* text = line)
            {
                // Suspended until it is in the job; extended startup information; no window.
                Check(CreateProcess(null, text, 0, 0, true, 0x4 | 0x00080000 | 0x08000000, 0,
                    Environment.SystemDirectory, &startup, &created));
            }

            childIn.Dispose();
            childOut.Dispose();
            var processHandle = new SafeProcessHandle(created.Process, true);
            using var thread = new SafeFileHandle(created.Thread, true);
            var job = CreateJobObject(0, null);
            try
            {
                var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
                {
                    Basic = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                    {
                        // Active processes, process memory, die on unhandled exception, kill on close.
                        LimitFlags = 0x8 | 0x100 | 0x400 | 0x2000,
                        ActiveProcessLimit = 1,
                    },
                    ProcessMemoryLimit = (nuint)memoryLimit,
                };
                Check(!job.IsInvalid);
                Check(SetInformationJobObject(job, 9, &limits, sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)));
                Check(AssignProcessToJobObject(job, processHandle));
                Check(ResumeThread(thread) != -1);
            }
            catch
            {
                TerminateProcess(processHandle, 1);
                processHandle.Dispose();
                job.Dispose();
                throw;
            }

            var utf8 = new UTF8Encoding(false);
            return new SandboxedProcess(
                job, processHandle,
                new StreamWriter(new FileStream(hostIn, FileAccess.Write, 1), utf8) { AutoFlush = true, NewLine = "\n" },
                new StreamReader(new FileStream(hostOut, FileAccess.Read, 1), utf8));
        }
        finally
        {
            if (attributes != 0)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }

            FreeSid(sid);
        }
    }

    private static readonly Lock Setup = new();
    private static bool registered;

    /// <summary>
    /// Registers the container and opens the worker's folder to it. One at a time: Windows fails when
    /// the same profile is created twice at once.
    /// </summary>
    private static void Prepare(string directory, SecurityIdentifier sid)
    {
        lock (Setup)
        {
            // Windows starts a process in a container only once its profile exists for this user.
            for (var attempt = 1; !registered; attempt++)
            {
                var result = CreateAppContainerProfile(Container, Container, "Larik scripts", 0, 0, out var profile);
                if (result == 0)
                {
                    FreeSid(profile);
                }

                registered = result == 0 || result == unchecked((int)0x800700B7);
                if (!registered)
                {
                    if (attempt >= 3)
                    {
                        Marshal.ThrowExceptionForHR(result);
                    }

                    // Another process may be creating it.
                    Thread.Sleep(50);
                }
            }

            AllowRead(directory, sid);
        }
    }

    /// <summary>Lets the container read the worker's own folder, and nothing else of the writer's.</summary>
    private static void AllowRead(string directory, SecurityIdentifier sid)
    {
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        var rule = new FileSystemAccessRule(
            sid, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow);
        if (!security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(known => known.IdentityReference.Equals(sid) && known.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute)))
        {
            security.AddAccessRule(rule);
            info.SetAccessControl(security);
        }
    }

    public void Kill() => TerminateJobObject(job, 1);

    public void Dispose()
    {
        Kill();
        job.Dispose();
        process.Dispose();
        try
        {
            Input.Dispose();
        }
        catch (IOException)
        {
        }

        Output.Dispose();
    }

    private static void Check(bool done)
    {
        if (!done)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int Length;
        public nint Descriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_CAPABILITIES
    {
        public nint AppContainerSid;
        public nint Capabilities;
        public int CapabilityCount;
        public int Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public nint Reserved2, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public nint AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic;
        public IO_COUNTERS Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateAppContainerProfile(
        string name, string display, string description, nint capabilities, int count, out nint sid);

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DeriveAppContainerSidFromAppContainerName(string name, out nint sid);

    [LibraryImport("advapi32.dll")]
    private static partial nint FreeSid(nint sid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, SECURITY_ATTRIBUTES* attributes, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(SafeHandle handle, int mask, int flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool UpdateProcThreadAttribute(
        nint list, int flags, nint attribute, void* value, nint size, nint previous, nint returned);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcess(
        string? application, char* command, nint processAttributes, nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inherit, int flags, nint environment, string directory,
        STARTUPINFOEX* startup, PROCESS_INFORMATION* information);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateJobObject(nint attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(SafeHandle job, int type, void* information, int length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeHandle job, SafeHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int ResumeThread(SafeHandle thread);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeHandle process, int code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeHandle job, int code);
}
