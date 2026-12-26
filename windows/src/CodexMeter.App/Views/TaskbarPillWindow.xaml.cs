using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CodexMeter.App.Interop;
using CodexMeter.Core.Layout;
using CodexMeter.Core.Models;

namespace CodexMeter.App.Views;

public partial class TaskbarPillWindow : Window
{
    private readonly DispatcherTimer _weeklyTimer;
    private QuotaSnapshot _snapshot = QuotaSnapshot.Unavailable();
    private bool _isCompact;
    private bool _showingWeekly;
    private bool _showingCards;
    private IntPtr _hwnd;

    public event Action? Clicked;
    public event Action? RightClicked;

    public TaskbarPillWindow()
    {
        InitializeComponent();
        var countdown = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        countdown.Tick += (_, _) => Render();
        countdown.Start();
        _weeklyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _weeklyTimer.Tick += (_, _) =>
        {
            _weeklyTimer.Stop();
            _showingCards = _showingWeekly && _snapshot.ResetCredits != null;
            _showingWeekly = false;
            if (_showingCards) _weeklyTimer.Start();
            Render();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyToolWindowStyles(_hwnd);
    }

    public void UpdateSnapshot(QuotaSnapshot snapshot)
    {
        _snapshot = snapshot;
        _showingCards = false;
        _weeklyTimer.Stop();
        _showingWeekly = false;
        Render();
    }

    public void ShowWeeklyBriefly(QuotaSnapshot snapshot)
    {
        _snapshot = snapshot;
        if (_isCompact || snapshot.WeeklyMenuBarTitle(DateTimeOffset.Now) is null)
        {
            Render();
            return;
        }
        _showingWeekly = true;
        Render();
        _weeklyTimer.Stop();
        _weeklyTimer.Start();
    }

    public void ApplyPlacement(TaskbarPlacementResult placement)
    {
        if (!placement.IsVisible)
        {
            if (IsVisible) Hide();
            return;
        }

        _isCompact = placement.IsCompact;
        Left = placement.Left;
        Top = placement.Top;
        Width = placement.Width;
        Height = placement.Height;
        Render();

        if (!IsVisible) Show();
        RaiseWithoutActivation();
    }

    private long _nextRaise;

    public void RestoreIfBehindTaskbar()
    {
        // Explorer can reorder topmost windows without moving or resizing the taskbar.
        if (!IsVisible || _hwnd == IntPtr.Zero || Environment.TickCount64 < _nextRaise ||
            !Win32Native.GetWindowRect(_hwnd, out var rect)) return;

        var center = new System.Drawing.Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var hit = Win32Native.WindowFromPoint(center);
        if (hit == IntPtr.Zero || hit == _hwnd) return;
        var tray = Win32Native.FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || Win32Native.GetAncestor(hit, Win32Native.GA_ROOT) != tray) return;

        _nextRaise = Environment.TickCount64 + 1000;
        RaiseWithoutActivation();
        MeterLog.Write(Win32Native.WindowFromPoint(center) == _hwnd
            ? "任务栏遮挡：已恢复置顶" : "任务栏遮挡：等待重试");
    }

    private void RaiseWithoutActivation()
    {
        if (_hwnd != IntPtr.Zero)
            Win32Native.SetWindowPos(_hwnd, Win32Native.HWND_TOPMOST, 0, 0, 0, 0,
                Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
    }

    public (double PreferredWidth, double MinWidth) MeasureDesiredWidths()
    {
        var now = DateTimeOffset.Now;
        double Measure(string title) => new FormattedText(
            title,
            System.Globalization.CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(PillText.FontFamily, PillText.FontStyle, PillText.FontWeight, PillText.FontStretch),
            PillText.FontSize,
            System.Windows.Media.Brushes.Black,
            VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;

        var weekly = _snapshot.WeeklyMenuBarTitle(now)?.Replace(" | ", "  ") ?? "";
        double width = Math.Max(Measure(_snapshot.MenuBarTitle(now)), Measure(weekly));
        return (Math.Clamp(Math.Ceiling(width + 16), 128, 178), Math.Ceiling(Measure("100%") + 18));
    }

    private void Render()
    {
        var now = DateTimeOffset.Now;
        string text;
        string tooltip;

        if (_snapshot.IsUnavailable)
        {
            text = _snapshot.SourceNote == null ? "查询中" : "失败";
            tooltip = _snapshot.SourceNote ?? "正在连接 Codex";
        }
        else if (_showingCards && _snapshot.ResetCredits is { } cards)
        {
            text = tooltip = $"重置卡 {cards.AvailableCount} 次";
        }
        else if (_showingWeekly && !_isCompact && _snapshot.WeeklyMenuBarTitle(now) is { } weeklyTitle)
        {
            text = weeklyTitle.Replace(" | ", "  ");
            tooltip = $"周额度剩余 {_snapshot.WeeklyRemainingPercent}% · {_snapshot.WeeklyResetDateText}";
        }
        else if (_isCompact)
        {
            text = _snapshot.IsUnavailable ? "—" : _snapshot.PercentText;
            tooltip = _snapshot.IsUnavailable
                ? _snapshot.Diagnostic.ToUserMessage()
                : $"{_snapshot.PrimaryQuotaShortLabel}额度剩余 {_snapshot.RemainingPercent}% · {_snapshot.ResetText(now)}恢复";
        }
        else
        {
            text = $"{_snapshot.PercentText}  {_snapshot.ShortResetText(now)}";
            tooltip = _snapshot.IsUnavailable
                ? _snapshot.Diagnostic.ToUserMessage()
                : $"{_snapshot.PrimaryQuotaShortLabel}额度剩余 {_snapshot.RemainingPercent}% · {_snapshot.FreshnessLabel} · {_snapshot.ResetText(now)}恢复";
        }

        PillText.Text = text;
        PillBorder.ToolTip = tooltip;

        // One alpha step keeps the entire text area hit-testable on layered windows.
        PillBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0));
        bool light = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 1) is 1;
        PillText.Foreground = light ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => Clicked?.Invoke();
    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e) => RightClicked?.Invoke();
}
