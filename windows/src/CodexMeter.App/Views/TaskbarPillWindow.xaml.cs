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
    private IntPtr _hwnd;

    public event Action? Clicked;
    public event Action? RightClicked;

    public TaskbarPillWindow()
    {
        InitializeComponent();
        _weeklyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _weeklyTimer.Tick += (_, _) =>
        {
            _weeklyTimer.Stop();
            _showingWeekly = false;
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
        if (_hwnd != IntPtr.Zero)
        {
            Win32Native.SetWindowPos(
                _hwnd,
                Win32Native.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
        }
    }

    public (double PreferredWidth, double MinWidth) MeasureDesiredWidths()
    {
        var now = DateTimeOffset.Now;
        var fullText = _snapshot.MenuBarTitle(now);
        var formatted = new FormattedText(
            fullText,
            System.Globalization.CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(PillText.FontFamily, PillText.FontStyle, PillText.FontWeight, PillText.FontStretch),
            PillText.FontSize,
            System.Windows.Media.Brushes.Black,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        var preferred = Math.Ceiling(formatted.Width + 20);
        return (Math.Clamp(preferred, 92, 160), 62);
    }

    private void Render()
    {
        var now = DateTimeOffset.Now;
        string text;
        string tooltip;

        if (_showingWeekly && !_isCompact && _snapshot.WeeklyMenuBarTitle(now) is { } weeklyTitle)
        {
            text = weeklyTitle;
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
            text = _snapshot.MenuBarTitle(now);
            tooltip = _snapshot.IsUnavailable
                ? _snapshot.Diagnostic.ToUserMessage()
                : $"{_snapshot.PrimaryQuotaShortLabel}额度剩余 {_snapshot.RemainingPercent}% · {_snapshot.FreshnessLabel} · {_snapshot.ResetText(now)}恢复";
        }

        PillText.Text = text;
        PillBorder.ToolTip = tooltip;

        var (bg, fg, border) = ResolveColors(_snapshot);
        PillBorder.Background = new SolidColorBrush(bg);
        PillBorder.BorderBrush = new SolidColorBrush(border);
        PillText.Foreground = new SolidColorBrush(fg);
    }

    private static (System.Windows.Media.Color Bg, System.Windows.Media.Color Fg, System.Windows.Media.Color Border) ResolveColors(QuotaSnapshot snap)
    {
        if (snap.IsUnavailable)
        {
            return (
                System.Windows.Media.Color.FromArgb(225, 240, 242, 245),
                System.Windows.Media.Color.FromRgb(45, 50, 56),
                System.Windows.Media.Color.FromArgb(90, 120, 130, 140)
            );
        }

        return snap.RemainingPercent switch
        {
            <= 20 => (
                System.Windows.Media.Color.FromArgb(238, 255, 200, 199),
                System.Windows.Media.Color.FromRgb(74, 18, 19),
                System.Windows.Media.Color.FromArgb(120, 220, 80, 80)
            ),
            <= 45 => (
                System.Windows.Media.Color.FromArgb(238, 248, 232, 182),
                System.Windows.Media.Color.FromRgb(58, 45, 11),
                System.Windows.Media.Color.FromArgb(120, 205, 165, 45)
            ),
            _ => (
                System.Windows.Media.Color.FromArgb(238, 184, 243, 209),
                System.Windows.Media.Color.FromRgb(16, 63, 40),
                System.Windows.Media.Color.FromArgb(120, 52, 168, 102)
            )
        };
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => Clicked?.Invoke();
    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e) => RightClicked?.Invoke();
}
