using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using CodexMeter.App.Platform;
using CodexMeter.App.Services;
using CodexMeter.App.ViewModels;
using CodexMeter.App.Views;
using CodexMeter.Core.Layout;

namespace CodexMeter.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private NotifyIcon? _trayIcon;
    private Icon? _currentIcon;
    private IntPtr _currentIconHandle;
    private QuotaStore? _store;
    private TaskbarPillWindow? _pillWindow;
    private StatusPanelWindow? _panelWindow;
    private TaskbarMonitorService? _taskbarMonitor;
    private TaskbarPlacementResult? _lastPlacement;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\CodexMeter_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        var balloonService = new NotificationBalloonService();
        _store = new QuotaStore(Dispatcher, balloonService);
        _pillWindow = new TaskbarPillWindow();
        _panelWindow = new StatusPanelWindow(_store);
        _taskbarMonitor = new TaskbarMonitorService();

        _trayIcon = CreateTrayIcon();
        balloonService.AttachTrayIcon(_trayIcon);

        _pillWindow.Clicked += () =>
        {
            if (_store.Snapshot.IsUnavailable) _store.Refresh();
            else _panelWindow?.ToggleNearPill(_pillWindow);
        };
        _pillWindow.RightClicked += ShowTrayContextMenu;

        _store.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(QuotaStore.Snapshot))
            {
                Dispatcher.Invoke(() =>
                {
                    if (_store is null || _pillWindow is null || _taskbarMonitor is null) return;
                    _pillWindow.UpdateSnapshot(_store.Snapshot);
                    UpdateTrayIconAppearance();
                    var (prefW, minW) = _pillWindow.MeasureDesiredWidths();
                    _taskbarMonitor.UpdateDesiredSize(prefW, minW, 30);
                });
            }
        };

        _store.RefreshCompleted += snapshot =>
        {
            Dispatcher.Invoke(() =>
            {
                _pillWindow?.ShowWeeklyBriefly(snapshot);
            });
        };

        _taskbarMonitor.PlacementUpdated += (placement, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                if (_pillWindow is null || _panelWindow is null) return;
                if (!placement.IsVisible && _panelWindow.IsVisible)
                {
                    _panelWindow.Hide();
                }
                if (_lastPlacement != placement)
                {
                    _lastPlacement = placement;
                    _pillWindow.ApplyPlacement(placement);
                }
                else if (placement.IsVisible)
                {
                    _pillWindow.RestoreIfBehindTaskbar();
                }
            });
        };

        MeterLog.Write("启动，自动刷新间隔 5 分钟");
        _store.Start();
        var (initPref, initMin) = _pillWindow.MeasureDesiredWidths();
        _taskbarMonitor.UpdateDesiredSize(initPref, initMin, 30);
        _taskbarMonitor.Start();
    }

    private NotifyIcon CreateTrayIcon()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开 / 收起面板", null, (_, _) =>
        {
            if (_pillWindow is not null) _panelWindow?.ToggleNearPill(_pillWindow);
        });
        menu.Items.Add("立即刷新", null, (_, _) =>
        {
            _store?.RefreshManually();
        });
        menu.Items.Add("查看错误日志", null, (_, _) =>
            System.Diagnostics.Process.Start("notepad.exe", $"\"{MeterLog.LogPath}\""));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 Codex 额度", null, (_, _) => Shutdown());

        var icon = new NotifyIcon
        {
            Text = "Codex 额度",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left && _pillWindow is not null)
            {
                _panelWindow?.ToggleNearPill(_pillWindow);
            }
        };
        (_currentIcon, _currentIconHandle) = CreateDotIcon(Color.FromArgb(23, 166, 115));
        icon.Icon = _currentIcon;
        return icon;
    }

    private void ShowTrayContextMenu()
    {
        if (_trayIcon?.ContextMenuStrip is { } menu)
        {
            menu.Show(Cursor.Position);
        }
    }

    private void UpdateTrayIconAppearance()
    {
        if (_trayIcon is null || _store is null) return;
        var snap = _store.Snapshot;
        var color = snap.IsUnavailable
            ? Color.Gray
            : snap.RemainingPercent switch
            {
                <= 20 => Color.FromArgb(229, 72, 77),
                <= 45 => Color.FromArgb(224, 168, 25),
                _ => Color.FromArgb(23, 166, 115)
            };

        var (nextIcon, nextHandle) = CreateDotIcon(color);
        _trayIcon.Icon = nextIcon;
        _currentIcon?.Dispose();
        if (_currentIconHandle != IntPtr.Zero) CodexMeter.App.Interop.Win32Native.DestroyIcon(_currentIconHandle);
        _currentIcon = nextIcon;
        _currentIconHandle = nextHandle;

        var tip = snap.IsUnavailable ? "Codex 额度：未获取" : $"Codex 额度：{snap.RemainingPercent}% 剩余";
        _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    private static (Icon Icon, IntPtr Handle) CreateDotIcon(Color fill)
    {
        using var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(Color.FromArgb(180, 255, 255, 255), 1.2f);
        g.FillEllipse(brush, 2, 2, 12, 12);
        g.DrawEllipse(pen, 2, 2, 12, 12);
        var handle = bmp.GetHicon();
        return (Icon.FromHandle(handle), handle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _taskbarMonitor?.Dispose();
        _store?.Dispose();
        _trayIcon?.Dispose();
        _currentIcon?.Dispose();
        if (_currentIconHandle != IntPtr.Zero) CodexMeter.App.Interop.Win32Native.DestroyIcon(_currentIconHandle);
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
