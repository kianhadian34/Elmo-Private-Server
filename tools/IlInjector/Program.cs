using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ElmoSimulator.IlInjector;

/// <summary>
/// Injects `ilprobe.dll` into a running process with the classic CreateRemoteThread + LoadLibraryW sequence.
/// </summary>
/// <remarks>
/// Kept deliberately small: this tool exists only to get <c>tools/IlProbe</c> into the game so it can call
/// <c>ClientIL.Dumper.Run()</c> through Mono. It does not modify the game, its files, or the shipped patcher.
/// </remarks>
public static class Program
{
    private const uint ProcessAllAccess = 0x001F0FFF;
    private const uint MemCommit = 0x00001000;
    private const uint MemReserve = 0x00002000;
    private const uint MemRelease = 0x00008000;
    private const uint PageReadWrite = 0x04;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr attributes, UIntPtr stackSize, IntPtr start, IntPtr parameter, uint flags, out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: IlInjector <process-name> <path-to-ilprobe.dll>");
            return 2;
        }

        string processName = Path.GetFileNameWithoutExtension(args[0]);
        string dllPath = Path.GetFullPath(args[1]);

        if (!File.Exists(dllPath))
        {
            Console.Error.WriteLine($"dll not found: {dllPath}");
            return 2;
        }

        Process[] matches = Process.GetProcessesByName(processName);

        // Several clients can share the image name (the Steam install is usually running too). Only the
        // standalone build under F:\Exilium Standalone Global is ever injected.
        Process[] standalone = matches
            .Where(process =>
            {
                try
                {
                    return process.MainModule?.FileName?.Contains("Exilium Standalone", StringComparison.OrdinalIgnoreCase) == true;
                }
                catch (Exception)
                {
                    return false;
                }
            })
            .ToArray();

        if (standalone.Length > 0) matches = standalone;

        if (matches.Length == 0)
        {
            Console.Error.WriteLine($"process not running: {processName}");
            return 3;
        }

        Process target = matches[0];
        Console.WriteLine($"target {target.ProcessName} pid {target.Id} ({(Environment.Is64BitProcess ? "x64" : "x86")})");
        Console.WriteLine($"dll    {dllPath}");

        IntPtr process = OpenProcess(ProcessAllAccess, false, (uint)target.Id);

        if (process == IntPtr.Zero)
        {
            Console.Error.WriteLine($"OpenProcess failed: {Marshal.GetLastWin32Error()}");
            return 4;
        }

        try
        {
            byte[] payload = System.Text.Encoding.Unicode.GetBytes(dllPath + "\0");
            UIntPtr size = (UIntPtr)(uint)payload.Length;

            IntPtr remote = VirtualAllocEx(process, IntPtr.Zero, size, MemCommit | MemReserve, PageReadWrite);

            if (remote == IntPtr.Zero)
            {
                Console.Error.WriteLine($"VirtualAllocEx failed: {Marshal.GetLastWin32Error()}");
                return 5;
            }

            try
            {
                if (!WriteProcessMemory(process, remote, payload, size, out _))
                {
                    Console.Error.WriteLine($"WriteProcessMemory failed: {Marshal.GetLastWin32Error()}");
                    return 6;
                }

                IntPtr loadLibrary = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");

                if (loadLibrary == IntPtr.Zero)
                {
                    Console.Error.WriteLine("LoadLibraryW not resolved");
                    return 7;
                }

                IntPtr thread = CreateRemoteThread(process, IntPtr.Zero, UIntPtr.Zero, loadLibrary, remote, 0, out uint threadId);

                if (thread == IntPtr.Zero)
                {
                    Console.Error.WriteLine($"CreateRemoteThread failed: {Marshal.GetLastWin32Error()}");
                    return 8;
                }

                Console.WriteLine($"remote thread {threadId} started, waiting...");

                uint wait = WaitForSingleObject(thread, 30_000);
                Console.WriteLine(wait == 0 ? "module loaded" : $"wait returned {wait}");

                CloseHandle(thread);
                return wait == 0 ? 0 : 9;
            }
            finally
            {
                VirtualFreeEx(process, remote, UIntPtr.Zero, MemRelease);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
