using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace LocalMind.AgentHub.Core;

public static partial class Sandbox
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObjectW(IntPtr attrs, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool TerminateJobObject(IntPtr job, uint code);
    [DllImport("kernel32.dll")] private static extern uint ResumeThread(IntPtr thread);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSidToSidW(string s, out IntPtr sid);
    [StructLayout(LayoutKind.Sequential)] private struct SidAndAttributes { public IntPtr Sid; public uint Attributes; }

    /// <summary>One program, its arguments (never a shell string), folders it may write and read, and whether it gets outbound network. Its stdin, stdout and stderr are files only the parent opened.</summary>
    public sealed record ProcessSpec(string Exe, IReadOnlyList<string> Args, string WorkFolder, IReadOnlyDictionary<string, string> Env, string? StdinText, bool Network, IReadOnlyList<string> ReadFolders, IReadOnlyList<string> WriteFolders, string LogFolder, string? RawCommandLine = null);

    /// <summary>A process inside the boundary and inside a job object, so stopping it stops everything it started.</summary>
    public sealed class Running : IDisposable
    {
        internal IntPtr Process, Job;
        public string OutFile { get; internal set; } = "";
        public string ErrFile { get; internal set; } = "";
        public bool Wait(TimeSpan t) => WaitForSingleObject(Process, (uint)Math.Min(t.TotalMilliseconds, uint.MaxValue - 1)) == 0;
        public int ExitCode { get { GetExitCodeProcess(Process, out uint c); return (int)c; } }
        public void Kill() { if (Job != IntPtr.Zero) TerminateJobObject(Job, 1); }
        public string ReadErr() { try { using var f = new FileStream(ErrFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var r = new StreamReader(f); return r.ReadToEnd(); } catch (IOException) { return ""; } }
        public void Dispose() { if (Job != IntPtr.Zero) { CloseHandle(Job); Job = IntPtr.Zero; } if (Process != IntPtr.Zero) { CloseHandle(Process); Process = IntPtr.Zero; } }
    }

    private static bool AlreadyReadable(string folder)
    {
        string full = Path.GetFullPath(folder);
        foreach (var root in new[] { Environment.GetEnvironmentVariable("SystemRoot"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
            if (!string.IsNullOrEmpty(root) && full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string QuoteArg(string a) => Quote(a);

    private static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"']) < 0) return a;
        var sb = new StringBuilder("\""); int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { sb.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
            sb.Append('\\', slashes).Append(c); slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }

    public static Running Start(ProcessSpec spec)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("No boundary is driven on this platform.");
        Directory.CreateDirectory(spec.LogFolder);
        foreach (var f in spec.WriteFolders) Grant(f, true);
        foreach (var f in spec.ReadFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (AlreadyReadable(f)) continue; // system and program folders already allow packaged apps to read
            try { Grant(f, false); } catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException) { } // the start below reports it if the folder truly cannot be read
        }
        string id = Guid.NewGuid().ToString("N")[..8];
        string inF = Path.Combine(spec.LogFolder, id + ".in"), outF = Path.Combine(spec.LogFolder, id + ".out"), errF = Path.Combine(spec.LogFolder, id + ".err");
        File.WriteAllText(inF, spec.StdinText ?? "", new UTF8Encoding(false));
        using var hin = File.OpenHandle(inF, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var hout = File.OpenHandle(outF, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using var herr = File.OpenHandle(errF, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        IntPtr[] hs = [hin.DangerousGetHandle(), hout.DangerousGetHandle(), herr.DangerousGetHandle()];
        foreach (var h in hs) SetHandleInformation(h, 1, 1);
        var cmd = new StringBuilder(); if (spec.RawCommandLine != null) cmd.Append(spec.RawCommandLine); else { cmd.Append(Quote(spec.Exe)); foreach (var a in spec.Args) cmd.Append(' ').Append(Quote(a)); }
        string env = string.Concat(spec.Env.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value}\0")) + "\0";
        IntPtr envPtr = Marshal.StringToHGlobalUni(env), sid = Sid(), capSidPtr = IntPtr.Zero, capsArr = IntPtr.Zero;
        IntPtr capsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityCapabilities>()), handlesPtr = Marshal.AllocHGlobal(IntPtr.Size * 3), list = IntPtr.Zero;
        var job = CreateJobObjectW(IntPtr.Zero, null);
        try
        {
            var caps = new SecurityCapabilities { AppContainerSid = sid };
            if (spec.Network)
            {
                if (!ConvertStringSidToSidW("S-1-15-3-1", out capSidPtr)) throw new Win32Exception(Marshal.GetLastWin32Error());
                capsArr = Marshal.AllocHGlobal(Marshal.SizeOf<SidAndAttributes>());
                Marshal.StructureToPtr(new SidAndAttributes { Sid = capSidPtr, Attributes = 4 }, capsArr, false);
                caps.Capabilities = capsArr; caps.CapabilityCount = 1;
            }
            Marshal.StructureToPtr(caps, capsPtr, false);
            for (int i = 0; i < 3; i++) Marshal.WriteIntPtr(handlesPtr, i * IntPtr.Size, hs[i]);
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(list, 2, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x20009, capsPtr, (IntPtr)Marshal.SizeOf<SecurityCapabilities>(), IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x20002, handlesPtr, (IntPtr)(IntPtr.Size * 3), IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var si = new StartupInfoEx { lpAttributeList = list };
            si.StartupInfo.cb = (uint)Marshal.SizeOf<StartupInfoEx>(); si.StartupInfo.dwFlags = 0x100; si.StartupInfo.hStdInput = hs[0]; si.StartupInfo.hStdOutput = hs[1]; si.StartupInfo.hStdError = hs[2];
            // EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT | CREATE_SUSPENDED
            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x00080000 | 0x08000000 | 0x00000400 | 0x00000004, envPtr, spec.WorkFolder, ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The sandboxed process could not be started: " + spec.Exe);
            try
            {
                var limit = Marshal.AllocHGlobal(144); // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64
                try
                {
                    for (int i = 0; i < 144; i++) Marshal.WriteByte(limit, i, 0);
                    Marshal.WriteInt32(limit, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    if (!SetInformationJobObject(job, 9, limit, 144) || !AssignProcessToJobObject(job, pi.hProcess)) { TerminateProcess(pi.hProcess, 1); throw new Win32Exception(Marshal.GetLastWin32Error(), "The process could not be placed in its job."); }
                }
                finally { Marshal.FreeHGlobal(limit); }
                ResumeThread(pi.hThread);
            }
            finally { CloseHandle(pi.hThread); }
            var run = new Running { Process = pi.hProcess, Job = job, OutFile = outF, ErrFile = errF };
            job = IntPtr.Zero;
            return run;
        }
        finally
        {
            if (job != IntPtr.Zero) CloseHandle(job);
            if (list != IntPtr.Zero) { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); }
            Marshal.FreeHGlobal(capsPtr); Marshal.FreeHGlobal(handlesPtr); Marshal.FreeHGlobal(envPtr); if (capsArr != IntPtr.Zero) Marshal.FreeHGlobal(capsArr);
        }
    }

    /// <summary>The environment a boundary process gets: system essentials and a private home, never the owner's own profile or variables.</summary>
    public static Dictionary<string, string> CleanEnv(string home)
    {
        string win = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        return new()
        {
            ["SystemRoot"] = win, ["windir"] = win, ["PATH"] = Path.Combine(win, "System32") + ";" + win, ["ComSpec"] = Path.Combine(win, "System32", "cmd.exe"), ["PATHEXT"] = ".COM;.EXE;.BAT;.CMD",
            ["HOME"] = home, ["USERPROFILE"] = home, ["APPDATA"] = Path.Combine(home, "AppData", "Roaming"), ["LOCALAPPDATA"] = Path.Combine(home, "AppData", "Local"), ["TEMP"] = Path.Combine(home, "tmp"), ["TMP"] = Path.Combine(home, "tmp"),
            ["CLAUDE_CONFIG_DIR"] = Path.Combine(home, ".claude"), ["CODEX_HOME"] = Path.Combine(home, ".codex"),
        };
    }
}
