using System.Runtime.InteropServices;

namespace MonitorFusion.Core.Services;

/// <summary>Reads another process's command line (Windows 8.1 and later), for trigger filters.</summary>
public static class ProcessInfo
{
    /// <summary>The command line of process <paramref name="pid"/>, or "" when it cannot be read (e.g. elevated processes).</summary>
    public static string CommandLine(int pid)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return string.Empty;
        try
        {
            int size = 4096;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int status = NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, size, out int needed);
                    if (status == STATUS_INFO_LENGTH_MISMATCH && needed > size) { size = needed; continue; }
                    if (status != 0) return string.Empty;
                    // The buffer starts with a UNICODE_STRING that points into the same buffer.
                    var text = Marshal.PtrToStructure<UNICODE_STRING>(buffer);
                    return text.Buffer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            return string.Empty;
        }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING { public ushort Length, MaximumLength; public IntPtr Buffer; }

    private const int ProcessCommandLineInformation = 60;
    private const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int length, out int returnLength);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
