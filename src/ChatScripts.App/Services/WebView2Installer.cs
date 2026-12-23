using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

/// <summary>
/// Установка WebView2 Runtime для редактора VS Code, если его нет (урезанные или давно не обновлявшиеся Windows 10).
/// Скачивается официальный загрузчик Microsoft (≈2 МБ); без прав администратора он ставит WebView2 только для текущего
/// пользователя. Перед запуском проверяется цифровая подпись: действительная и выданная Microsoft.
/// </summary>
public static class WebView2Installer
{
    /// <summary>Официальная ссылка Microsoft на Evergreen Bootstrapper.</summary>
    private const string BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    public static async Task<bool> InstallAsync(ILogService log)
    {
        var path = Path.Combine(Path.GetTempPath(), "ChatScripts-WebView2Setup.exe");
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
            {
                var bytes = await http.GetByteArrayAsync(BootstrapperUrl);
                await File.WriteAllBytesAsync(path, bytes);
            }

            if (!IsTrustedMicrosoftFile(path))
            {
                log.Warn("WebView2 bootstrapper signature check failed; not started.");
                return false;
            }

            using var process = Process.Start(new ProcessStartInfo(path, "/silent /install") { UseShellExecute = false, CreateNoWindow = true });
            if (process is null) return false;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            await process.WaitForExitAsync(timeout.Token);
            log.Info($"WebView2 bootstrapper finished with code {process.ExitCode}.");
            return Controls.MonacoEditor.IsRuntimeInstalled();
        }
        catch (Exception ex)
        {
            log.Warn("WebView2 installation failed: " + ex.Message);
            return false;
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Файл ещё занят — останется во временной папке.
            }
        }
    }

    /// <summary>Подпись Authenticode действительна (WinVerifyTrust) и выдана Microsoft Corporation.</summary>
    private static bool IsTrustedMicrosoftFile(string path)
    {
        if (!VerifySignature(path)) return false;
        try
        {
#pragma warning disable SYSLIB0057 // нужен сертификат подписи файла, а не загрузка сертификата из файла
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.Subject.Contains("O=Microsoft Corporation", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool VerifySignature(string path)
    {
        var fileInfo = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = path };
        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, filePtr, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = filePtr,
                dwStateAction = 0,
                dwProvFlags = 0x00000080,  // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(filePtr);
        }
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
