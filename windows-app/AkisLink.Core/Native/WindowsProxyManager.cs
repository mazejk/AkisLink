using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace AkisLink.Core.Native;

public sealed class ProxyBackupState
{
    public int? ProxyEnable { get; set; }
    public string? ProxyServer { get; set; }
    public string? ProxyOverride { get; set; }
    public string? AutoConfigUrl { get; set; }
}

/// <summary>
/// Manages per-user Windows system HTTP proxy settings (HKCU Internet Settings) with zero
/// Administrator privileges, crash-safe backup/restore, and instant WinINet notification.
/// </summary>
public static class WindowsProxyManager
{
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string BackupFileName = "proxy-backup.json";
    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    public static string BuildProxyOverride(bool bypassLan) =>
        bypassLan
            ? "<local>;127.*;10.*;192.168.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;169.254.*"
            : "<local>";

    public static bool HasPendingBackup(string runtimeDir) =>
        File.Exists(Path.Combine(runtimeDir, BackupFileName));

    public static async Task<bool> ProbeHttpProxyAsync(string host, int httpPort, CancellationToken ct = default)
    {
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(3)
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
            using var resp = await http.GetAsync($"http://{host}:{httpPort}/proxy.pac", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return false;
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return body.Contains("FindProxyForURL", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static ProxyBackupState CaptureCurrentFromRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: false);
        return new ProxyBackupState
        {
            ProxyEnable = key?.GetValue("ProxyEnable") is int pe ? pe : null,
            ProxyServer = key?.GetValue("ProxyServer") as string,
            ProxyOverride = key?.GetValue("ProxyOverride") as string,
            AutoConfigUrl = key?.GetValue("AutoConfigURL") as string
        };
    }

    public static void Enable(string runtimeDir, string host, int httpPort, bool bypassLan)
    {
        Directory.CreateDirectory(runtimeDir);
        string backupPath = Path.Combine(runtimeDir, BackupFileName);
        if (!File.Exists(backupPath))
        {
            var backup = CaptureCurrentFromRegistry();
            string json = JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true });
            ProcessNative.SaveTextAtomic(backupPath, json);
        }

        using var key = Registry.CurrentUser.CreateSubKey(InternetSettingsKey, writable: true)
                        ?? throw new InvalidOperationException("Cannot open HKCU Internet Settings key");
        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", $"{host}:{httpPort}", RegistryValueKind.String);
        key.SetValue("ProxyOverride", BuildProxyOverride(bypassLan), RegistryValueKind.String);
        key.DeleteValue("AutoConfigURL", throwOnMissingValue: false);
        NotifyWinInet();
    }

    public static bool RestoreIfNeeded(string runtimeDir)
    {
        string backupPath = Path.Combine(runtimeDir, BackupFileName);
        if (!File.Exists(backupPath)) return false;
        try
        {
            ProxyBackupState backup;
            try
            {
                backup = JsonSerializer.Deserialize<ProxyBackupState>(ProcessNative.ReadAllTextShared(backupPath)) ?? new ProxyBackupState { ProxyEnable = 0 };
            }
            catch (JsonException)
            {
                // Corrupt backup file: still disable the dead AkisLink proxy cleanly so internet is never permanently stuck.
                backup = new ProxyBackupState { ProxyEnable = 0 };
            }
            using var key = Registry.CurrentUser.CreateSubKey(InternetSettingsKey, writable: true);
            if (key != null)
            {
                if (backup.ProxyEnable.HasValue)
                    key.SetValue("ProxyEnable", backup.ProxyEnable.Value, RegistryValueKind.DWord);
                else
                    key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);

                RestoreStringOrDelete(key, "ProxyServer", backup.ProxyServer);
                RestoreStringOrDelete(key, "ProxyOverride", backup.ProxyOverride);
                RestoreStringOrDelete(key, "AutoConfigURL", backup.AutoConfigUrl);
            }
            NotifyWinInet();
            try { File.Delete(backupPath); } catch { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RestoreStringOrDelete(RegistryKey key, string name, string? value)
    {
        if (value == null) key.DeleteValue(name, throwOnMissingValue: false);
        else key.SetValue(name, value, RegistryValueKind.String);
    }

    private static void NotifyWinInet()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        catch { }
    }
}
