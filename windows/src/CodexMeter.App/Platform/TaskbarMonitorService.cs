using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using CodexMeter.App.Interop;
using CodexMeter.Core.Layout;

namespace CodexMeter.App.Platform;

public sealed class TaskbarMonitorService : IDisposable
{
    private readonly DispatcherTimer _fallbackTimer;
    private readonly DispatcherTimer _debounceTimer;
    private readonly Win32Native.WinEventDelegate _winEventDelegate;
    private readonly List<IntPtr> _hooks = [];
    private readonly int _ownPid = Environment.ProcessId;
    private DateTime _lastUiaScanUtc = DateTime.MinValue;
    private IReadOnlyList<HorizontalSpan> _cachedUiaSpans = [];
    private double _preferredWidth = 112;
    private double _minWidth = 70;
    private double _pillHeight = 30;

    public event Action<TaskbarPlacementResult, double>? PlacementUpdated;

    public TaskbarMonitorService()
    {
        _winEventDelegate = OnWinEvent;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(90)
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            EvaluateNow();
        };

        _fallbackTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _fallbackTimer.Tick += (_, _) => EvaluateNow();
    }

    public void Start()
    {
        InstallHook(Win32Native.EVENT_SYSTEM_FOREGROUND, Win32Native.EVENT_SYSTEM_FOREGROUND);
        InstallHook(Win32Native.EVENT_SYSTEM_MOVESIZEEND, Win32Native.EVENT_SYSTEM_MOVESIZEEND);
        InstallHook(Win32Native.EVENT_OBJECT_CREATE, Win32Native.EVENT_OBJECT_DESTROY);
        InstallHook(Win32Native.EVENT_OBJECT_LOCATIONCHANGE, Win32Native.EVENT_OBJECT_LOCATIONCHANGE);
        _fallbackTimer.Start();
        EvaluateNow();
    }

    public void UpdateDesiredSize(double preferredWidth, double minWidth, double pillHeight)
    {
        _preferredWidth = preferredWidth;
        _minWidth = minWidth;
        _pillHeight = pillHeight;
        EvaluateNow();
    }

    public void EvaluateNow()
    {
        var taskbarHwnd = Win32Native.FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(taskbarHwnd))
        {
            PlacementUpdated?.Invoke(new TaskbarPlacementResult(false, 0, 0, 0, 0, false), 1.0);
            return;
        }

        if (!Win32Native.GetWindowRect(taskbarHwnd, out var taskbarPx))
        {
            PlacementUpdated?.Invoke(new TaskbarPlacementResult(false, 0, 0, 0, 0, false), 1.0);
            return;
        }

        var dpi = Win32Native.GetDpiForWindow(taskbarHwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var isAutoHideHidden = IsTaskbarAutoHideHidden(taskbarHwnd, taskbarPx);
        var isFullscreen = IsOtherAppFullscreen(taskbarHwnd);

        if (isAutoHideHidden || isFullscreen)
        {
            PlacementUpdated?.Invoke(new TaskbarPlacementResult(false, 0, 0, 0, 0, false), scale);
            return;
        }

        var trayHwnd = Win32Native.FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        Win32Native.RECT trayPx = default;
        if (trayHwnd != IntPtr.Zero)
        {
            _ = Win32Native.GetWindowRect(trayHwnd, out trayPx);
        }

        var taskbarDip = ToRectBox(taskbarPx, scale);
        var trayDip = trayHwnd != IntPtr.Zero ? ToRectBox(trayPx, scale) : new RectBox(taskbarDip.Right, taskbarDip.Top, taskbarDip.Right, taskbarDip.Bottom);
        var occupied = CollectOccupiedSpans(taskbarHwnd, taskbarPx, trayPx, scale);

        var placement = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: taskbarDip,
            TrayRect: trayDip,
            OccupiedSpans: occupied,
            PreferredWidth: _preferredWidth,
            MinWidth: _minWidth,
            PillHeight: Math.Min(_pillHeight, Math.Max(22, taskbarDip.Height - 8)),
            Margin: 6,
            IsAutoHideHidden: isAutoHideHidden,
            IsOtherAppFullscreen: isFullscreen
        ));

        PlacementUpdated?.Invoke(placement, scale);
    }

    private void InstallHook(uint min, uint max)
    {
        var hook = Win32Native.SetWinEventHook(
            min,
            max,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            Win32Native.WINEVENT_OUTOFCONTEXT | Win32Native.WINEVENT_SKIPOWNPROCESS);
        if (hook != IntPtr.Zero) _hooks.Add(hook);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (idObject != 0 && eventType != Win32Native.EVENT_OBJECT_LOCATIONCHANGE) return;
        if (!_debounceTimer.IsEnabled) _debounceTimer.Start();
    }

    private static bool IsTaskbarAutoHideHidden(IntPtr taskbarHwnd, Win32Native.RECT taskbarPx)
    {
        var appBarData = new Win32Native.APPBARDATA { cbSize = Marshal.SizeOf<Win32Native.APPBARDATA>(), hWnd = taskbarHwnd };
        var state = Win32Native.SHAppBarMessage(Win32Native.ABM_GETSTATE, ref appBarData).ToInt64();
        if ((state & Win32Native.ABS_AUTOHIDE) == 0) return false;

        var monitor = Win32Native.MonitorFromWindow(taskbarHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(monitor, ref mi)) return false;

        // When auto-hide collapses, taskbar slides almost completely outside rcMonitor (leaving <= 4px).
        var visibleWidth = Math.Min(taskbarPx.Right, mi.rcMonitor.Right) - Math.Max(taskbarPx.Left, mi.rcMonitor.Left);
        var visibleHeight = Math.Min(taskbarPx.Bottom, mi.rcMonitor.Bottom) - Math.Max(taskbarPx.Top, mi.rcMonitor.Top);
        return visibleWidth <= 4 || visibleHeight <= 4;
    }

    private bool IsOtherAppFullscreen(IntPtr taskbarHwnd)
    {
        if (Win32Native.SHQueryUserNotificationState(out var qState) == 0)
        {
            if (qState is Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY
                or Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE
                or Win32Native.QUERY_USER_NOTIFICATION_STATE.QUNS_APP)
            {
                return true;
            }
        }

        var fg = Win32Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbarHwnd) return false;

        Win32Native.GetWindowThreadProcessId(fg, out var fgPid);
        if (fgPid == _ownPid) return false;

        var className = new StringBuilder(128);
        _ = Win32Native.GetClassName(fg, className, className.Capacity);
        var cls = className.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        var fgMonitor = Win32Native.MonitorFromWindow(fg, Win32Native.MONITOR_DEFAULTTONEAREST);
        var tbMonitor = Win32Native.MonitorFromWindow(taskbarHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        if (fgMonitor != tbMonitor) return false;

        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(fgMonitor, ref mi)) return false;

        Win32Native.RECT rect;
        if (Win32Native.DwmGetWindowAttribute(fg, Win32Native.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<Win32Native.RECT>()) != 0)
        {
            if (!Win32Native.GetWindowRect(fg, out rect)) return false;
        }

        const int tolerance = 2;
        return rect.Left <= mi.rcMonitor.Left + tolerance &&
               rect.Top <= mi.rcMonitor.Top + tolerance &&
               rect.Right >= mi.rcMonitor.Right - tolerance &&
               rect.Bottom >= mi.rcMonitor.Bottom - tolerance;
    }

    private IReadOnlyList<HorizontalSpan> CollectOccupiedSpans(
        IntPtr taskbarHwnd,
        Win32Native.RECT taskbarPx,
        Win32Native.RECT trayPx,
        double scale)
    {
        var spans = new List<HorizontalSpan>();

        // 1. Classic Win32 child windows inside Shell_TrayWnd (MSTaskListWClass / ReBarWindow32 / Start / Search).
        Win32Native.EnumChildWindows(taskbarHwnd, (child, _) =>
        {
            if (!Win32Native.IsWindowVisible(child)) return true;
            var sb = new StringBuilder(128);
            _ = Win32Native.GetClassName(child, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "TrayNotifyWnd" or "TrayClockWClass" or "TrayShowDesktopButtonWClass"
                or "Shell_TrayWnd" or "Windows.UI.Input.InputSite.WindowClass" or "DesktopWindowXamlSource")
            {
                return true;
            }

            if (cls is "MSTaskListWClass" or "Start" or "TrayButton" or "ReBarWindow32")
            {
                if (Win32Native.GetWindowRect(child, out var r) && r.Width > 0 && r.Height > 0)
                {
                    if (cls == "ReBarWindow32" && trayPx.Left > 0 && r.Right >= trayPx.Left - 8)
                    {
                        // ReBarWindow32 spans most of the taskbar on Win10; rely on inner MSTaskListWClass instead.
                        return true;
                    }
                    spans.Add(new HorizontalSpan(r.Left / scale, r.Right / scale));
                }
            }
            return true;
        }, IntPtr.Zero);

        // 2. Windows 11 XAML taskbar items (Start, Search, TaskView, Pinned/Running App Icons, Widgets) via UI Automation (throttled).
        if ((DateTime.UtcNow - _lastUiaScanUtc).TotalMilliseconds >= 450)
        {
            _lastUiaScanUtc = DateTime.UtcNow;
            _cachedUiaSpans = QueryWindows11TaskbarUiaSpans(taskbarHwnd, taskbarPx, trayPx, scale);
        }
        spans.AddRange(_cachedUiaSpans);

        return spans;
    }

    private IReadOnlyList<HorizontalSpan> QueryWindows11TaskbarUiaSpans(
        IntPtr taskbarHwnd,
        Win32Native.RECT taskbarPx,
        Win32Native.RECT trayPx,
        double scale)
    {
        var list = new List<HorizontalSpan>();
        try
        {
            var client = NativeUia.Create();
            var root = client.ElementFromHandle(taskbarHwnd);
            var condition = client.Or(client.Condition(NativeUia.ControlType, NativeUia.Button),
                client.Condition(NativeUia.ControlType, NativeUia.Edit));
            var elements = root.FindAll(NativeUia.Descendants, condition);
            int count = elements.Length();
            var trayLeftLimit = trayPx.Left > 0 ? trayPx.Left : taskbarPx.Right;
            var maxButtonWidthPx = Math.Min(320 * scale, taskbarPx.Width * 0.45);

            for (int i = 0; i < count; i++)
            {
                try
                {
                    var el = elements.At(i);
                    if (el.Property(NativeUia.ProcessId) is int pid && pid == _ownPid ||
                        el.Property(NativeUia.Offscreen) is true) continue;
                    if (el.Property(NativeUia.Bounds) is not double[] { Length: 4 } bounds) continue;
                    var rect = new System.Windows.Rect(bounds[0], bounds[1], bounds[2], bounds[3]);
                    if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) continue;
                    if (rect.Width > maxButtonWidthPx) continue;
                    // Ignore items inside the system tray area itself (already represented by TrayRect).
                    if (rect.Left >= trayLeftLimit - 2) continue;
                    if (rect.Top < taskbarPx.Top - 4 || rect.Bottom > taskbarPx.Bottom + 4) continue;

                    list.Add(new HorizontalSpan(rect.Left / scale, rect.Right / scale));
                }
                catch
                {
                    // Element may vanish mid-enumeration.
                }
            }
        }
        catch
        {
            // UIA is best-effort; fallback Win32 child enumeration still applies.
        }
        return list;
    }

    private static RectBox ToRectBox(Win32Native.RECT rect, double scale) =>
        new(rect.Left / scale, rect.Top / scale, rect.Right / scale, rect.Bottom / scale);

    public void Dispose()
    {
        _fallbackTimer.Stop();
        _debounceTimer.Stop();
        foreach (var hook in _hooks)
        {
            Win32Native.UnhookWinEvent(hook);
        }
        _hooks.Clear();
    }
}
