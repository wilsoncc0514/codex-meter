using System.Diagnostics;
using CodexMeter.App.Interop;
using static CodexMeter.App.Interop.NativeUia;
using CodexMeter.Core.Services;

namespace CodexMeter.App.Services;

internal sealed class MuseDesktop
{
    private const int Dialog = 50032, Text = 50020, ProgressBar = 50012;

    // Each poll runs on one MTA worker. A successful sample is valid for one
    // refresh interval, never across a process change or a failed refresh.
    private int _pid;
    private string? _closingDialogId;
    private const int AutomationId = 30011;
    private DateTimeOffset _nextSample;
    private string? _sample;
    private DateTimeOffset _retryAfter;
    private const int Menu = 50009, MenuItem = 50011, ClassName = 30012;
    private const int InvokePattern = 10000, ExpandPattern = 10005;
    private static readonly bool TracePolls =
        Environment.GetEnvironmentVariable("CODEXMETER_MUSE_TRACE") == "1";

    internal string ReadStatus(bool manual)
    {
        var processes = Process.GetProcessesByName("Muse.Root");
        try
        {
            foreach (var process in processes)
            {
                var hwnd = process.MainWindowHandle;
                if (hwnd == 0) continue;
                if (_pid != process.Id)
                {
                    _pid = process.Id;
                    _closingDialogId = null;
                    _sample = null;
                    _retryAfter = default;
                }
                var minimized = Win32Native.IsIconic(hwnd);
                if (TracePolls) MeterLog.Write($"Muse 检测：手动={manual}，最小化={minimized}");
                if (manual || DateTimeOffset.UtcNow >= _nextSample) _sample = null;
                // Visible windows still need a read-only check for user-opened settings.
                if (minimized && _sample != null) return _sample;
                var client = Create();
                // The main accessibility tree drops WebView2 when minimized.
                var bridge = Win32Native.FindWindowEx(hwnd, 0, "Microsoft.UI.Content.DesktopChildSiteBridge", null);
                var web = bridge == 0 ? 0 : Win32Native.FindWindowEx(bridge, 0, "Chrome_WidgetWin_0", null);
                var window = client.ElementFromHandle(web != 0 ? web : hwnd);
                var dialog = window.FindFirst(Descendants, client.Condition(ControlType, Dialog));
                // WebView2 can defer a closing animation while minimized. Do not
                // re-label that previous UI snapshot as a successful new refresh.
                if (_closingDialogId != null && dialog != null && DialogKey(dialog) == _closingDialogId)
                    return ReadFile("Muse 暂停了界面更新，恢复窗口后自动重试");
                _closingDialogId = null;
                MusePersonal? reading;
                if (dialog != null)
                {
                    reading = ParseDialog(client, dialog);
                    if (reading == null) return _sample ?? ReadFile("请在 Muse 设置中打开使用情况");
                    if (!manual && _sample == reading.Display) return _sample;
                }
                else
                {
                    if (_sample != null) return _sample;
                    if (!MuseRefreshPolicy.MayOpenSettings(manual, minimized, Background(process.Id)))
                        return ReadFile("未自动打开设置。可最小化 Muse，或手动刷新");
                    if (!manual && DateTimeOffset.UtcNow < _retryAfter) return ReadFile("等待 Muse 后台重试");
                    _retryAfter = DateTimeOffset.UtcNow.AddMinutes(1);
                    var view = new SettingsView(this, client, window, hwnd, process.Id, manual, minimized);
                    MeterLog.Write($"Muse 查询：手动={manual}，最小化={minimized}");
                    var foreground = Win32Native.GetForegroundWindow();
                    reading = new MuseSettingsQuery(view, message => MeterLog.Write($"Muse 查询：{message}")).Run(minimized);
                    MeterLog.Write($"Muse 查询：前台未变={foreground == Win32Native.GetForegroundWindow()}");
                }
                if (reading == null) return ReadFile("未读取到用量，等待 Muse 后台重试");
                _retryAfter = default;
                _nextSample = DateTimeOffset.UtcNow.AddMinutes(5);
                _sample = reading.Display;
                var source = dialog != null ? "已打开的使用情况页" : manual ? "手动刷新" : "最小化自动刷新";
                MeterLog.Write($"Muse 个人版：读取成功（{source}）");
                return _sample;
            }
            _sample = null;
            _closingDialogId = null;
            _pid = 0;
            return ReadFile("等待 Muse 在后台运行");
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static bool Background(int pid)
    {
        var foreground = Win32Native.GetForegroundWindow();
        return foreground != 0 && Win32Native.GetWindowThreadProcessId(foreground, out var active) != 0 && active != pid;
    }

    private static string DialogKey(IElement dialog)
    {
        // AutomationId alone may be shared by successive settings dialogs.
        return dialog.Property(30000) is int[] { Length: > 0 } runtime
            ? "runtime:" + string.Join(".", runtime)
            : "automation:" + dialog.Property(AutomationId);
    }

    private sealed class SettingsView(MuseDesktop reader, IUIAutomation client, IElement window,
        nint hwnd, int pid, bool manual, bool minimized) : IMuseSettingsView
    {
        private readonly bool _startedInBackground = Background(pid);
        private readonly object _dialogCondition = client.Condition(ControlType, Dialog);
        private readonly object _menuCondition = client.Condition(ControlType, Menu);
        private IExpandCollapse? _menu;
        private IInvoke? _enter;
        private string? _ownedKey;

        public bool Safe()
        {
            if (Win32Native.GetWindowThreadProcessId(hwnd, out var owner) == 0 || owner != pid) return false;
            var background = Background(pid);
            var nowMinimized = Win32Native.IsIconic(hwnd);
            return minimized == nowMinimized && (!_startedInBackground || background) &&
                MuseRefreshPolicy.MayOpenSettings(manual, nowMinimized, background);
        }

        private IElement? CurrentDialog() => window.FindFirst(Descendants, _dialogCondition);
        private IElement? CurrentMenu() => window.FindFirst(Descendants, _menuCondition);

        public bool Expand()
        {
            var button = window.FindFirst(Descendants, client.Condition(Name, "设置"));
            if (button?.Property(ControlType) is not NativeUia.Button ||
                button.Property(ClassName) is not string cls || !cls.Contains("hatch-dock-reveal-item") ||
                button.Pattern(ExpandPattern) is not IExpandCollapse menu || menu.State() != 0 ||
                CurrentDialog() != null || CurrentMenu() != null || !Safe()) return false;
            _menu = menu;
            menu.Expand();
            return true;
        }

        public bool FindEntry()
        {
            // WebView2 may expose the item before updating the button's State.
            var popup = CurrentMenu();
            if (popup?.Property(Name) is not "设置") return false;
            var item = popup.FindFirst(Descendants, client.Condition(Name, "设置 Ctrl+,"));
            if (item?.Property(ControlType) is not MenuItem ||
                item.Pattern(InvokePattern) is not IInvoke enter) return false;
            _enter = enter;
            return true;
        }

        public bool Enter()
        {
            if (_enter == null || CurrentDialog() != null || !Safe()) return false;
            _enter.Invoke();
            return true;
        }

        public bool FindSettings()
        {
            var dialog = CurrentDialog();
            if (dialog?.Property(Name) is not "设置") return false;
            _ownedKey = DialogKey(dialog);
            return true;
        }

        private IElement? OwnedDialog()
        {
            var dialog = CurrentDialog();
            return dialog?.Property(Name) is "设置" && DialogKey(dialog) == _ownedKey ? dialog : null;
        }

        public MusePersonal? ReadUsage() =>
            OwnedDialog() is { } dialog ? ParseDialog(client, dialog) : null;

        public void Collapse()
        {
            if (CurrentDialog() == null && CurrentMenu()?.Property(Name) is "设置" &&
                _menu?.State() == 1 && Safe()) _menu.Collapse();
        }

        public bool Close()
        {
            var close = OwnedDialog()?.FindFirst(Descendants, client.Condition(Name, "关闭"));
            if (close?.Property(ControlType) is not NativeUia.Button ||
                close.Pattern(InvokePattern) is not IInvoke exit || !Safe()) return false;
            reader._closingDialogId = _ownedKey;
            exit.Invoke();
            return true;
        }

        public bool IsClosed()
        {
            if (CurrentDialog() != null) return false;
            reader._closingDialogId = null;
            return true;
        }
    }

    private static MusePersonal? ParseDialog(IUIAutomation client, IElement dialog)
    {
        if (dialog.Property(Name) is not "设置") return null;
        var header = dialog.FindFirst(Descendants, client.Condition(Name, "使用情况"));
        if (header?.Property(ControlType) is not MuseDesktop.Text) return null;
        var walker = client.RawViewWalker();
        var plan = walker.Next(header);
        if (plan == null) return null;
        var reset = walker.Next(plan);
        if (reset?.Property(Name) is not string resetLabel) return null;
        var used = walker.Next(reset);
        if (used?.Property(Name) is not string usageLabel) return null;
        var bar = walker.Next(used);
        if (bar?.Property(ControlType) is not MuseDesktop.ProgressBar) return null;
        string? extra = null;
        var extraTitle = walker.Next(bar);
        if (extraTitle?.Property(Name) is "额外的使用额度" && walker.Next(extraTitle) is { } description)
            extra = walker.Next(description)?.Property(Name) as string;

        return MusePersonal.Parse(resetLabel, usageLabel, extra);
    }

    private static string ReadFile(string missing)
    {
        var file = new FileInfo(Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "CodexMeter", "muse-usage.json"));
        if (!file.Exists) return missing;
        if (file.Length > 65536) return "同步文件过大，请检查或打开 Muse 使用情况";
        var json = File.ReadAllText(file.FullName);
        var summary = MuseParser.ParseLocalUsage(json);
        if (summary == null) return "同步文件无效，请检查或打开 Muse 使用情况";
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var updated = doc.RootElement.TryGetProperty("updated_at", out var stamp)
            && stamp.ValueKind == System.Text.Json.JsonValueKind.String
            && stamp.TryGetDateTimeOffset(out var time) ? time : file.LastWriteTimeUtc;
        var now = DateTimeOffset.UtcNow;
        var week = summary.Windows[0];
        if (updated > now.AddMinutes(5) || now - updated > TimeSpan.FromHours(2) || week.ResetsAt <= now)
            return "同步已过期，请打开 Muse 使用情况";
        var reset = week.ResetsAt is { } end ? $" · {end.LocalDateTime:M月d日 HH:mm}重置" : "";
        var extraLine = $"额外剩余 {summary.ExtraTokens ?? "未提供"}";
        return $"周剩余 {week.Remaining}%{reset}\n{extraLine}（文件同步 {updated.LocalDateTime:HH:mm}）";
    }
}
