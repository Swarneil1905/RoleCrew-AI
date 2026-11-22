using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace LocalMind.AgentHub.Core;

public sealed record SandboxStatus(string Platform, string Boundary, bool Enforced, string Detail);
public sealed record SandboxResult(int ExitCode, bool TimedOut, string Output);

/// <summary>
/// The boundary around coding workers and local checks. Windows: an AppContainer, a process identity that can reach only the folders it was granted and has no network capability.
/// Linux (bubblewrap) and macOS (sandbox-exec) are detected and reported but not driven: nothing is run unsandboxed on a platform where enforcement is off.
/// </summary>
public static partial class Sandbox
{
    private const string Profile = "LocalMind.AgentHub.Worker";

    [StructLayout(LayoutKind.Sequential)] private struct SecurityCapabilities { public IntPtr AppContainerSid; public IntPtr Capabilities; public uint CapabilityCount; public uint Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo { public uint cb; public string? lpReserved, lpDesktop, lpTitle; public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public ushort wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] private struct StartupInfoEx { public StartupInfo StartupInfo; public IntPtr lpAttributeList; }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public IntPtr hProcess, hThread; public uint dwProcessId, dwThreadId; }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] private static extern int CreateAppContainerProfile(string name, string display, string description, IntPtr caps, uint count, out IntPtr sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertSidToStringSid(IntPtr sid, out string str);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? cwd, ref StartupInfoEx si, out ProcessInformation pi);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private static SandboxStatus? cached;
    /// <summary>Test seam: pretend enforcement is unavailable, to show the disabled state.</summary>
    public static bool ForceUnavailable { get; set; }

    public static SandboxStatus Status()
    {
        if (ForceUnavailable) return new(Environment.OSVersion.Platform.ToString(), "none", false, "Enforcement is switched off for this check.");
        if (cached != null) return cached;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                string probe = Path.Combine(Path.GetTempPath(), "agenthub-sandbox-probe-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(probe);
                try { var r = RunShell("echo probe", probe, TimeSpan.FromSeconds(10)); cached = r.ExitCode == 0 ? new("Windows", "AppContainer (restricted process identity)", true, "Folders must be granted to the container; no network capability is granted.") : new("Windows", "none", false, $"The AppContainer probe exited with {r.ExitCode}."); }
                finally { try { Directory.Delete(probe, true); } catch (IOException) { } }
            }
            catch (Exception e) when (e is Win32Exception or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or UnauthorizedAccessException)
            { cached = new("Windows", "none", false, "AppContainer could not be started: " + e.Message); }
            return cached!;
        }
        if (OperatingSystem.IsLinux()) return cached = new("Linux", "bubblewrap (bwrap)", false, OnPath("bwrap") ? "bwrap is installed, but this build does not drive it yet, so nothing is isolated." : "bwrap is not installed.");
        if (OperatingSystem.IsMacOS()) return cached = new("macOS", "sandbox-exec", false, "Detected but not driven by this build: nothing is isolated.");
        return cached = new(Environment.OSVersion.Platform.ToString(), "none", false, "No supported boundary on this platform.");
    }

    private static bool OnPath(string exe) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(d => { try { return File.Exists(Path.Combine(d, exe)); } catch (ArgumentException) { return false; } });

    private static IntPtr Sid()
    {
        int hr = CreateAppContainerProfile(Profile, "LocalMind Agent Hub worker", "Runs coding workers and local checks with no access beyond granted folders.", IntPtr.Zero, 0, out var sid);
        if (hr == unchecked((int)0x800700B7)) hr = DeriveAppContainerSidFromAppContainerName(Profile, out sid);
        if (hr != 0) throw new Win32Exception(hr, "Could not create the AppContainer profile.");
        return sid;
    }

    /// <summary>Lets the container read and write one folder (and read/execute another, such as a tool's install folder). Nothing else is granted.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Grant(string folder, bool write)
    {
        ConvertSidToStringSid(Sid(), out var s);
        var di = new DirectoryInfo(folder);
        var sec = di.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(s), write ? FileSystemRights.FullControl : FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(sec);
    }

    /// <summary>Runs <paramref name="command"/> in <paramref name="folder"/> inside the boundary. Output is captured through a file in that folder, the only place the container can write.</summary>
    public static SandboxResult RunShell(string command, string folder, TimeSpan timeout, params string[] readOnlyFolders)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("No boundary is driven on this platform.");
        folder = Path.GetFullPath(folder);
        Grant(folder, true);
        foreach (var f in readOnlyFolders) Grant(f, false);
        string outFile = Path.Combine(folder, ".agenthub-sandbox-output-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        var cmd = new StringBuilder($"cmd.exe /d /s /c \"{command} > \"{outFile}\" 2>&1\"");
        var sid = Sid();
        var caps = new SecurityCapabilities { AppContainerSid = sid };
        IntPtr capsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityCapabilities>()), list = IntPtr.Zero;
        Marshal.StructureToPtr(caps, capsPtr, false);
        try
        {
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x20009, capsPtr, (IntPtr)Marshal.SizeOf<SecurityCapabilities>(), IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var si = new StartupInfoEx { lpAttributeList = list };
            si.StartupInfo.cb = (uint)Marshal.SizeOf<StartupInfoEx>();
            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /*EXTENDED_STARTUPINFO_PRESENT*/ | 0x08000000 /*CREATE_NO_WINDOW*/, IntPtr.Zero, folder, ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The sandboxed process could not be started.");
            try
            {
                bool done = WaitForSingleObject(pi.hProcess, (uint)timeout.TotalMilliseconds) == 0;
                if (!done) TerminateProcess(pi.hProcess, 1);
                GetExitCodeProcess(pi.hProcess, out uint code);
                string output = File.Exists(outFile) ? File.ReadAllText(outFile) : "";
                return new(done ? (int)code : -1, !done, output);
            }
            finally { CloseHandle(pi.hProcess); CloseHandle(pi.hThread); try { File.Delete(outFile); } catch (IOException) { } }
        }
        finally { if (list != IntPtr.Zero) { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); } Marshal.FreeHGlobal(capsPtr); }
    }
}
