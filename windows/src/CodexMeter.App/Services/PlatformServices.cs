using System.Diagnostics;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexMeter.App.Services;

public static class LaunchAtLoginService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CodexMeter";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null)
            {
                error = "无法打开开机启动注册表项";
                return false;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    error = "无法获取当前可执行文件路径";
                    return false;
                }
                key.SetValue(ValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

public sealed class SpeechBroadcastService : IDisposable
{
    private readonly object _lock = new();
    private dynamic? _voice;

    public void Speak(string text)
    {
        Task.Run(() =>
        {
            try
            {
                lock (_lock)
                {
                    if (_voice is null)
                    {
                        var type = Type.GetTypeFromProgID("SAPI.SpVoice");
                        if (type is null) return;
                        _voice = Activator.CreateInstance(type);
                    }
                    // SVSFlagsAsync = 1, SVSFPurgeBeforeSpeak = 2
                    _voice?.Speak(text, 3);
                }
            }
            catch
            {
                // Best effort speech output.
            }
        });
    }

    public void Stop()
    {
        try
        {
            lock (_lock)
            {
                // Purge any pending speech.
                _voice?.Speak("", 3);
            }
        }
        catch
        {
            // Ignore.
        }
    }

    public void Dispose() => Stop();
}

public sealed class NotificationBalloonService
{
    private NotifyIcon? _trayIcon;

    public void AttachTrayIcon(NotifyIcon icon) => _trayIcon = icon;

    public void Show(string title, string body, ToolTipIcon icon = ToolTipIcon.Info)
    {
        try
        {
            _trayIcon?.ShowBalloonTip(5000, title, body, icon);
        }
        catch
        {
            // Best effort Windows notification.
        }
    }
}
