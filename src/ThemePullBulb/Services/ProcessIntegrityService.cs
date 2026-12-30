using System.Runtime.InteropServices;

namespace ThemePullBulb.Services;

public static class ProcessIntegrityService
{
    public const uint UntrustedIntegrityRid = 0x0000;
    public const uint LowIntegrityRid = 0x1000;
    public const uint MediumIntegrityRid = 0x2000;
    public const uint HighIntegrityRid = 0x3000;

    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;

    public static bool IsBelowMediumIntegrity(uint integrityRid)
        => integrityRid < MediumIntegrityRid;

    public static bool IsCurrentProcessLowIntegrity()
        => TryGetCurrentProcessIntegrityRid() is uint rid && IsBelowMediumIntegrity(rid);

    public static uint? TryGetCurrentProcessIntegrityRid()
    {
        IntPtr tokenHandle = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;

        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out tokenHandle))
            {
                return null;
            }

            _ = GetTokenInformation(tokenHandle, TokenIntegrityLevel, IntPtr.Zero, 0, out uint requiredLength);
            if (requiredLength == 0 || requiredLength > 4096)
            {
                return null;
            }

            buffer = Marshal.AllocHGlobal((int)requiredLength);
            if (!GetTokenInformation(tokenHandle, TokenIntegrityLevel, buffer, requiredLength, out _))
            {
                return null;
            }

            IntPtr sidPtr = Marshal.ReadIntPtr(buffer);
            if (sidPtr == IntPtr.Zero)
            {
                return null;
            }

            IntPtr countPtr = GetSidSubAuthorityCount(sidPtr);
            if (countPtr == IntPtr.Zero)
            {
                return null;
            }

            byte subAuthorityCount = Marshal.ReadByte(countPtr);
            if (subAuthorityCount == 0)
            {
                return null;
            }

            IntPtr ridPtr = GetSidSubAuthority(sidPtr, (uint)(subAuthorityCount - 1));
            if (ridPtr == IntPtr.Zero)
            {
                return null;
            }

            return unchecked((uint)Marshal.ReadInt32(ridPtr));
        }
        catch
        {
            return null;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            if (tokenHandle != IntPtr.Zero)
            {
                CloseHandle(tokenHandle);
            }
        }
    }

    public static string BuildLowIntegrityGuidance(string? executablePath)
    {
        string targetDisplay = string.IsNullOrWhiteSpace(executablePath)
            ? "ThemePullBulb.exe"
            : executablePath;

        return
            "当前进程处于 Windows 低完整性级别（Low Integrity），Windows 会阻止写入系统主题注册表及注册任务栏托盘图标。\n\n" +
            $"通常是因为所在目录带有低完整性继承标签：{targetDisplay}\n\n" +
            "建议将整个 ThemePullBulb 文件夹移至常规目录（例如 D:\\Apps\\ThemePullBulb）后重新运行，或重新发布以修复可执行文件完整性级别。";
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        uint tokenInformationLength,
        out uint returnLength);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
