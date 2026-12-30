using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace MemoryBridge.Service;

/// <summary>Resolves the real process on the other end of a named pipe (never trusts message-reported identity).</summary>
public static class ProcessIdentity
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenUser = 1;
    private const uint Th32csSnapProcess = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, uint length, out uint returnLength);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    public static PeerProcessInfo? ResolveClientInfo(IntPtr pipeHandle)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(pipeHandle, out var pid) || pid == 0) return null;
            return ProcessIdentity.IsSameUser((int)pid) ? ForProcess((int)pid) : null;
        }
        catch
        {
            return null;
        }
    }

    public static PeerProcessInfo? ForProcess(int pid)
    {
        var path = GetImagePath((uint)pid);
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        string hash;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch
        {
            return null;
        }
        try
        {
            using var child = Process.GetProcessById(pid);
            var peer = new PeerProcessInfo
            {
                ExePath = path, ExeSha256 = hash, ProcessId = pid,
                StartTicks = child.StartTime.ToUniversalTime().Ticks
            };
            try
            {
                var parentId = GetParentId(pid);
                if (parentId <= 0 || !IsSameUser(parentId)) return peer;
                using var parent = Process.GetProcessById(parentId);
                // 父进程已退出且 PID 已被复用时，不能把新进程当作启动宿主。
                if (parent.StartTime > child.StartTime) return peer;
                var parentPath = GetImagePath((uint)parentId);
                if (string.IsNullOrEmpty(parentPath)) return peer;
                using var file = File.OpenRead(parentPath);
                var digest = Convert.ToHexString(SHA256.HashData(file));
                if (parent.HasExited || child.HasExited) return peer;
                peer.ParentExe = parentPath;
                peer.ParentSha256 = digest;
                var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
                if (handle == IntPtr.Zero) return peer;
                try { peer.Instance = ReadInstance(handle); }
                finally { CloseHandle(handle); }
            }
            catch { /* 无法核实启动关系时只保留本人进程的身份。 */ }
            return peer;
        }
        catch { return null; }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass,
        IntPtr buffer, int length, out int needed);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    // 从管道对端的实际启动参数取唯一实例名，不保存或输出命令行。
    private static string? ReadInstance(IntPtr handle)
    {
        const int ProcessCommandLineInformation = 60;
        NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out var size);
        if (size < 2 * IntPtr.Size || size > 131072) return null;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out _) != 0)
                return null;
            var length = (ushort)Marshal.ReadInt16(buffer);
            var data = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            var offset = data.ToInt64() - buffer.ToInt64();
            if (length == 0 || length % 2 != 0 || offset < 0 || offset > size - length) return null;
            var args = CommandLineToArgvW(Marshal.PtrToStringUni(data, length / 2), out var count);
            if (args == IntPtr.Zero) return null;
            try
            {
                string? Arg(int i) => Marshal.PtrToStringUni(Marshal.ReadIntPtr(args, i * IntPtr.Size));
                string? instance = null;
                for (var i = 1; i < count; i++)
                {
                    if (Arg(i) != "--instance") continue;
                    if (instance != null || ++i >= count) return null;
                    instance = Arg(i);
                }
                return instance;
            }
            finally { LocalFree(args); }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static bool IsSameUser(int pid)
    {
        IntPtr proc = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (proc == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(proc, TokenQuery, out var token)) return false;
            try
            {
                GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out var len);
                if (len == 0) return false;
                var buf = Marshal.AllocHGlobal((int)len);
                try
                {
                    if (!GetTokenInformation(token, TokenUser, buf, len, out _)) return false;
                    var sidPtr = Marshal.ReadIntPtr(buf);
                    var sid = new SecurityIdentifier(sidPtr);
                    var current = WindowsIdentity.GetCurrent().User;
                    return current is not null && sid.Equals(current);
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(proc);
        }
    }

    private static string? GetImagePath(uint pid)
    {
        IntPtr proc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (proc == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (!QueryFullProcessImageNameW(proc, 0, sb, ref size)) return null;
            return sb.ToString(0, (int)size);
        }
        finally
        {
            CloseHandle(proc);
        }
    }

    private static int GetParentId(int pid)
    {
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return 0;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return 0;
            do
            {
                if (entry.th32ProcessID == (uint)pid)
                {
                    return (int)entry.th32ParentProcessID;
                }
            } while (Process32NextW(snap, ref entry));
            return 0;
        }
        finally
        {
            CloseHandle(snap);
        }
    }
}
