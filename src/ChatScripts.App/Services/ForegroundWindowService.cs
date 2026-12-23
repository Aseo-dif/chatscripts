using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ChatScripts.App.Native;

namespace ChatScripts.App.Services;

public enum TargetAccess
{
    Allowed,

    /// <summary>Процесс окна работает с более высоким уровнем целостности (администратор) — UIPI заблокирует ввод.</summary>
    Elevated,
}

public interface IForegroundWindowService
{
    IntPtr GetForeground();
    bool IsValid(IntPtr hwnd);
    bool BelongsToThisProcess(IntPtr hwnd);
    TargetAccess CheckAccess(IntPtr hwnd);

    /// <summary>Имя exe процесса окна — только для технического лога ошибок.</summary>
    string GetProcessName(IntPtr hwnd);

    Task<bool> ActivateAndWaitAsync(IntPtr hwnd, int timeoutMs);
}

/// <summary>Определение активного окна и проверка ограничений UIPI. Заголовки окон не читаются.</summary>
public sealed class ForegroundWindowService : IForegroundWindowService
{
    private const int SECURITY_MANDATORY_MEDIUM_RID = 0x2000;

    private readonly uint _currentPid = (uint)Environment.ProcessId;
    private readonly Lazy<int> _ownIntegrity = new(() => GetIntegrityLevel(NativeMethods.GetCurrentProcess(), ownsHandle: false) ?? SECURITY_MANDATORY_MEDIUM_RID);

    public IntPtr GetForeground() => NativeMethods.GetForegroundWindow();

    public bool IsValid(IntPtr hwnd) => hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd);

    public bool BelongsToThisProcess(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == _currentPid;
    }

    public TargetAccess CheckAccess(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return TargetAccess.Allowed;

        var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            // Нет доступа даже на ограниченный запрос — защищённый или повышенный процесс.
            return Marshal.GetLastPInvokeError() == NativeMethods.ERROR_ACCESS_DENIED && _ownIntegrity.Value <= SECURITY_MANDATORY_MEDIUM_RID
                ? TargetAccess.Elevated
                : TargetAccess.Allowed;
        }

        var level = GetIntegrityLevel(process, ownsHandle: true, out var accessDenied);
        if (level is null)
            return accessDenied && _ownIntegrity.Value <= SECURITY_MANDATORY_MEDIUM_RID ? TargetAccess.Elevated : TargetAccess.Allowed;

        return level.Value > _ownIntegrity.Value ? TargetAccess.Elevated : TargetAccess.Allowed;
    }

    public string GetProcessName(IntPtr hwnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return "pid:" + pid;
            try
            {
                var sb = new StringBuilder(1024);
                var size = sb.Capacity;
                return NativeMethods.QueryFullProcessImageName(process, 0, sb, ref size) ? Path.GetFileName(sb.ToString()) : "pid:" + pid;
            }
            finally
            {
                NativeMethods.CloseHandle(process);
            }
        }
        catch
        {
            return "unknown";
        }
    }

    public async Task<bool> ActivateAndWaitAsync(IntPtr hwnd, int timeoutMs)
    {
        if (!IsValid(hwnd)) return false;
        if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        NativeMethods.SetForegroundWindow(hwnd);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (NativeMethods.GetForegroundWindow() == hwnd) return true;
            await Task.Delay(10);
        }

        return NativeMethods.GetForegroundWindow() == hwnd;
    }

    private static int? GetIntegrityLevel(IntPtr process, bool ownsHandle) => GetIntegrityLevel(process, ownsHandle, out _);

    private static int? GetIntegrityLevel(IntPtr process, bool ownsHandle, out bool accessDenied)
    {
        accessDenied = false;
        try
        {
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token))
            {
                accessDenied = Marshal.GetLastPInvokeError() == NativeMethods.ERROR_ACCESS_DENIED;
                return null;
            }

            try
            {
                NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, IntPtr.Zero, 0, out var length);
                if (length <= 0) return null;
                var buffer = Marshal.AllocHGlobal(length);
                try
                {
                    if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, buffer, length, out _)) return null;
                    // TOKEN_MANDATORY_LABEL { SID_AND_ATTRIBUTES { PSID Sid; DWORD Attributes; } }
                    var sid = Marshal.ReadIntPtr(buffer);
                    var count = Marshal.ReadByte(NativeMethods.GetSidSubAuthorityCount(sid));
                    if (count == 0) return null;
                    return Marshal.ReadInt32(NativeMethods.GetSidSubAuthority(sid, (uint)(count - 1)));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Integrity check failed: " + ex.Message);
            return null;
        }
        finally
        {
            if (ownsHandle) NativeMethods.CloseHandle(process);
        }
    }
}
