using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Navigation;
using CodexMeter.App.Interop;
using CodexMeter.App.ViewModels;
using CodexMeter.Core.Models;
using CodexMeter.Core.Services;
using Microsoft.Win32;

namespace CodexMeter.App.Views;

public partial class StatusPanelWindow : Window
{
    private readonly QuotaStore _store;
    private bool _suppressDeactivate;

    public StatusPanelWindow(QuotaStore store)
    {
        _store = store;
        InitializeComponent();
        BuildDynamicStyles();
        _store.PropertyChanged += OnStorePropertyChanged;
        ApplyTheme();
        RenderAll();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindows11Backdrop(hwnd, IsDarkTheme(), acrylic: true);
    }

    public void ToggleNearPill(TaskbarPillWindow pill)
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        _store.NoteUserActivity();
        _store.Refresh(forceExternal: true);

        Height = _store.PublicNewsEnabled ? 600 : 520;
        var workArea = SystemParameters.WorkArea;
        var targetLeft = pill.IsVisible
            ? pill.Left + (pill.Width - Width) / 2.0
            : workArea.Right - Width - 10;

        Left = Math.Clamp(targetLeft, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - Width - 8));
        var targetTop = pill.IsVisible
            ? pill.Top - Height - 10
            : workArea.Bottom - Height - 10;

        if (targetTop < workArea.Top + 8)
        {
            targetTop = pill.IsVisible ? pill.Top + pill.Height + 10 : workArea.Top + 8;
        }
        Top = Math.Clamp(targetTop, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - Height - 8));

        ApplyTheme();
        RenderAll();

        _suppressDeactivate = true;
        Show();
        Activate();
        Dispatcher.BeginInvoke(() => _suppressDeactivate = false, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_suppressDeactivate || MorePopup.IsOpen) return;
        Hide();
    }

    private void OnStorePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsVisible) return;
        Dispatcher.Invoke(RenderAll);
    }

    private void RenderAll()
    {
        Height = _store.PublicNewsEnabled ? 600 : 520;
        RenderHeaderAndMenu();
        RenderCodexOverview();
        RenderResetCredits();
        RenderAntigravity();
        RenderWorkBuddy();
        RenderPublicNews();
    }

    private void RenderHeaderAndMenu()
    {
        var snap = _store.Snapshot;
        var now = DateTimeOffset.Now;
        HeaderSourceText.Text = $"{snap.CompactSource} · {snap.CompactUpdateTime}";
        HeaderSourceText.ToolTip = snap.DiagnosticText;
        HeaderSourceText.Foreground = snap.IsUnavailable
            ? System.Windows.Media.Brushes.IndianRed
            : (snap.Freshness == QuotaFreshness.Stale
                ? System.Windows.Media.Brushes.DarkOrange
                : SecondaryBrush());

        RefreshButton.IsEnabled = !_store.IsRefreshing;
        RefreshButton.ToolTip = _store.IsRefreshing ? "正在通过 ChatGPT 查询额度" : "刷新额度";
        RefreshIconText.Text = _store.IsRefreshing ? "…" : "↻";

        LoginButton.Visibility = snap.RequiresCodexLogin ? Visibility.Visible : Visibility.Collapsed;
        LoginSeparator.Visibility = snap.RequiresCodexLogin ? Visibility.Visible : Visibility.Collapsed;

        NotifTrailingText.Text = _store.NotificationsEnabled ? "已开启" : "已关闭";
        NewsTrailingText.Text = _store.PublicNewsEnabled ? "已开启" : "已关闭";
        LaunchTrailingText.Text = _store.LaunchAtLoginEnabled ? "已开启" : "已关闭";

        VoiceTitleText.Text = _store.VoiceBroadcastEnabled ? "关闭播报" : "开启播报";
        VoiceTrailingText.Text = _store.VoiceBroadcastEnabled ? "" : $"{_store.VoiceBroadcastIntervalMinutes} 分钟";
        VoiceIntervalsPanel.Visibility = _store.VoiceBroadcastEnabled ? Visibility.Visible : Visibility.Collapsed;
        Interval1Text.Text = $"{(_store.VoiceBroadcastIntervalMinutes == 1 ? "✓ " : "   ")}1 分钟";
        Interval5Text.Text = $"{(_store.VoiceBroadcastIntervalMinutes == 5 ? "✓ " : "   ")}5 分钟";
        Interval10Text.Text = $"{(_store.VoiceBroadcastIntervalMinutes == 10 ? "✓ " : "   ")}10 分钟";

        VersionPathText.Text = $"Codex 额度 0.4.6 (20)\n{Environment.ProcessPath ?? ""}";
        if (!string.IsNullOrWhiteSpace(_store.SettingsMessage))
        {
            SettingsMessageText.Text = _store.SettingsMessage;
            SettingsMessageText.Visibility = Visibility.Visible;
        }
        else
        {
            SettingsMessageText.Visibility = Visibility.Collapsed;
        }
        _ = now;
    }

    private void RenderCodexOverview()
    {
        var snap = _store.Snapshot;
        var now = DateTimeOffset.Now;

        PrimaryPercentText.Text = snap.PercentText;
        PrimaryLabelText.Text = snap.PrimaryQuotaLabel;
        ShortResetText.Text = snap.ShortResetText(now);
        ResetClockText.Text = snap.ResetClockText;

        var barMax = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 298.0;
        var ratio = Math.Clamp(snap.DisplayRemainingPercent / 100.0, 0, 1);
        ProgressFill.Width = Math.Max(snap.DisplayRemainingPercent > 0 ? 8 : 0, barMax * ratio);
        ProgressFill.Background = new SolidColorBrush(ResolveTintColor(snap));

        if (snap.HasSeparateWeeklyQuota)
        {
            WeeklyQuotaPanel.Visibility = Visibility.Visible;
            WeeklyPercentText.Text = snap.WeeklyPercentText;
            WeeklyResetDateText.Text = snap.WeeklyResetDateText;
        }
        else
        {
            WeeklyQuotaPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderResetCredits()
    {
        var summary = _store.Snapshot.ResetCredits;
        ResetCreditsListPanel.Children.Clear();
        ResetCreditsScroll.Visibility = Visibility.Collapsed;
        ResetCreditsNoteText.Visibility = Visibility.Collapsed;

        if (summary is null)
        {
            ResetCreditsSummaryText.Text = "暂不可用";
            ResetCreditsSummaryText.Foreground = SecondaryBrush();
            ResetCreditsEmptyText.Text = "未获取重置卡数据。请刷新；旧版接口、离线日志和额度缓存可能不提供此信息。";
            ResetCreditsEmptyText.Visibility = Visibility.Visible;
            return;
        }

        ResetCreditsSummaryText.Text = $"可用 {summary.AvailableCount} 次";
        ResetCreditsSummaryText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 166, 115));

        if (summary.AvailableCount == 0)
        {
            ResetCreditsEmptyText.Text = "当前没有可用重置卡";
            ResetCreditsEmptyText.Visibility = Visibility.Visible;
            return;
        }

        ResetCreditsEmptyText.Visibility = Visibility.Collapsed;
        if (summary.Credits is { Count: > 0 } credits)
        {
            ResetCreditsScroll.Visibility = Visibility.Visible;
            for (var i = 0; i < credits.Count; i++)
            {
                var credit = credits[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
                if (credit.ExpiresAt.HasValue)
                {
                    var local = credit.ExpiresAt.Value.LocalDateTime;
                    row.Children.Add(new TextBlock
                    {
                        Text = $"{i + 1}. {local:M月d日 HH:mm} 到期",
                        FontSize = 12,
                        Opacity = 0.75
                    });
                    if (credit.ExpiresAt.Value <= DateTimeOffset.UtcNow)
                    {
                        row.Children.Add(new TextBlock
                        {
                            Text = "    已到期，请刷新确认可用次数",
                            FontSize = 11.5,
                            Foreground = System.Windows.Media.Brushes.DarkOrange
                        });
                    }
                }
                else
                {
                    row.Children.Add(new TextBlock
                    {
                        Text = $"{i + 1}. 到期时间未提供",
                        FontSize = 12,
                        Opacity = 0.75
                    });
                }
                ResetCreditsListPanel.Children.Add(row);
            }
        }

        if (summary.Credits is null || summary.DetailsIncomplete)
        {
            ResetCreditsNoteText.Text = "接口未提供完整明细；可用次数以服务端为准。";
            ResetCreditsNoteText.Visibility = Visibility.Visible;
        }
    }

    private void RenderAntigravity()
    {
        AntigravityListPanel.Children.Clear();
        AntigravityBadgeText.Text = (_store.AntigravitySource, _store.AntigravityIsStale) switch
        {
            (AntigravitySource.UserStatusFallback, true) => "降级 · 可能过期",
            (AntigravitySource.UserStatusFallback, false) => "降级（仅单模型）",
            (_, true) => "可能过期",
            _ => ""
        };
        AntigravityBadgeText.Foreground = _store.AntigravityIsStale
            ? System.Windows.Media.Brushes.DarkOrange
            : SecondaryBrush();

        switch (_store.AntigravityStatus.Kind)
        {
            case AntigravityStatusKind.Loading:
                AntigravityEmptyText.Text = "正在读取本机额度…";
                AntigravityEmptyText.Visibility = Visibility.Visible;
                AntigravityScroll.Visibility = Visibility.Collapsed;
                break;
            case AntigravityStatusKind.Unavailable:
                AntigravityEmptyText.Text = "额度暂不可用，请确认 Antigravity 已打开并登录";
                AntigravityEmptyText.Visibility = Visibility.Visible;
                AntigravityScroll.Visibility = Visibility.Collapsed;
                break;
            case AntigravityStatusKind.Ready:
                AntigravityEmptyText.Visibility = Visibility.Collapsed;
                AntigravityScroll.Visibility = Visibility.Visible;
                var now = DateTimeOffset.UtcNow;
                foreach (var item in _store.AntigravityStatus.Windows)
                {
                    var container = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
                    var row = new Grid();
                    var title = _store.AntigravitySource == AntigravitySource.UserStatusFallback
                        ? item.Group
                        : $"{item.Group} · {FormatWindow(item.Window)}";

                    row.Children.Add(new TextBlock
                    {
                        Text = title,
                        FontSize = 12,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = $"{item.Remaining}% 剩余",
                        FontSize = 12,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                    });
                    container.Children.Add(row);

                    if (item.Reset.HasValue)
                    {
                        var resetText = item.Reset.Value <= now
                            ? "恢复时间已到，等待服务刷新"
                            : $"恢复：{item.Reset.Value.LocalDateTime:M月d日 HH:mm}";
                        container.Children.Add(new TextBlock
                        {
                            Text = resetText,
                            FontSize = 11,
                            Opacity = 0.7
                        });
                    }
                    AntigravityListPanel.Children.Add(container);
                }
                break;
        }
    }

    private void RenderWorkBuddy()
    {
        WorkBuddyBalanceGrid.Visibility = Visibility.Collapsed;
        WorkBuddyStatusText.Visibility = Visibility.Visible;

        switch (_store.WorkBuddyStatus.Kind)
        {
            case WorkBuddyStatusKind.Disconnected:
                WorkBuddyActionButton.Content = "连接";
                WorkBuddyStatusText.Text = "网页登录后直连 WorkBuddy 查询积分，凭据保存在本机加密存储";
                break;
            case WorkBuddyStatusKind.Connecting:
                WorkBuddyActionButton.Content = "取消";
                WorkBuddyStatusText.Text = "请在浏览器中完成 WorkBuddy 登录";
                break;
            case WorkBuddyStatusKind.Loading:
                WorkBuddyActionButton.Content = "断开";
                WorkBuddyStatusText.Text = "正在读取积分…";
                break;
            case WorkBuddyStatusKind.Unavailable:
                WorkBuddyActionButton.Content = "断开";
                WorkBuddyStatusText.Text = "积分暂不可用，可断开后重新连接";
                break;
            case WorkBuddyStatusKind.Ready:
                WorkBuddyActionButton.Content = "断开";
                WorkBuddyStatusText.Visibility = Visibility.Collapsed;
                WorkBuddyBalanceGrid.Visibility = Visibility.Visible;
                var bal = _store.WorkBuddyStatus.Balance!;
                var rem = bal.Remaining.ToString("0.##", CultureInfo.InvariantCulture);
                WorkBuddyBalanceText.Text = bal.Total.HasValue
                    ? $"{rem} / {bal.Total.Value.ToString("0.##", CultureInfo.InvariantCulture)}"
                    : rem;
                break;
        }
    }

    private void RenderPublicNews()
    {
        if (!_store.PublicNewsEnabled)
        {
            PublicNewsSection.Visibility = Visibility.Collapsed;
            return;
        }

        PublicNewsSection.Visibility = Visibility.Visible;
        PublicNewsSecondaryText.Visibility = Visibility.Collapsed;
        var state = _store.PublicNewsState;

        switch (state.Kind)
        {
            case PublicResetNewsKind.Loading:
                PublicNewsPrimaryText.Text = "正在获取公开消息…";
                PublicNewsPrimaryText.Foreground = SecondaryBrush();
                break;
            case PublicResetNewsKind.Unavailable:
                PublicNewsPrimaryText.Text = "消息暂不可用，请稍后重试";
                PublicNewsPrimaryText.Foreground = SecondaryBrush();
                break;
            case PublicResetNewsKind.Empty:
                PublicNewsPrimaryText.Text = "暂无有效公开消息";
                PublicNewsPrimaryText.Foreground = SecondaryBrush();
                break;
            case PublicResetNewsKind.Event when state.Event is { } evt:
                var kindLabel = evt.Status == "confirmed" ? "已报道" : "预告";
                var staleLabel = state.Stale ? " · 可能过期" : "";
                PublicNewsPrimaryText.Text = $"{kindLabel} · {evt.Title}{staleLabel}";
                PublicNewsPrimaryText.Foreground = evt.Status == "confirmed"
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 166, 115))
                    : System.Windows.Media.Brushes.DarkOrange;

                if (evt.Status == "announced" && evt.Schedule is { } sched)
                {
                    PublicNewsSecondaryText.Text = $"预计：{sched.From.LocalDateTime:M月d日 HH:mm} – {sched.Through.LocalDateTime:M月d日 HH:mm}";
                    PublicNewsSecondaryText.Visibility = Visibility.Visible;
                }
                else if (evt.Status == "confirmed" && evt.ConfirmedAt.HasValue)
                {
                    PublicNewsSecondaryText.Text = $"报道时间：{evt.ConfirmedAt.Value.LocalDateTime:M月d日 HH:mm}";
                    PublicNewsSecondaryText.Visibility = Visibility.Visible;
                }
                break;
        }
    }

    private void ApplyTheme()
    {
        var dark = IsDarkTheme();
        var cardBg = dark ? System.Windows.Media.Color.FromArgb(242, 32, 34, 38) : System.Windows.Media.Color.FromArgb(245, 250, 251, 253);
        var cardBorder = dark ? System.Windows.Media.Color.FromArgb(65, 255, 255, 255) : System.Windows.Media.Color.FromArgb(40, 0, 0, 0);
        var insetBg = dark ? System.Windows.Media.Color.FromArgb(22, 255, 255, 255) : System.Windows.Media.Color.FromArgb(14, 0, 0, 0);
        var insetBorder = dark ? System.Windows.Media.Color.FromArgb(30, 255, 255, 255) : System.Windows.Media.Color.FromArgb(22, 0, 0, 0);
        var fg = dark ? System.Windows.Media.Color.FromRgb(242, 244, 247) : System.Windows.Media.Color.FromRgb(26, 28, 32);

        CardBorder.Background = new SolidColorBrush(cardBg);
        CardBorder.BorderBrush = new SolidColorBrush(cardBorder);
        PopupBorder.Background = new SolidColorBrush(cardBg);
        PopupBorder.BorderBrush = new SolidColorBrush(cardBorder);
        CodexOverviewBorder.Background = new SolidColorBrush(insetBg);
        CodexOverviewBorder.BorderBrush = new SolidColorBrush(insetBorder);
        ProgressTrack.Background = new SolidColorBrush(insetBorder);
        Foreground = new SolidColorBrush(fg);
    }

    private void BuildDynamicStyles()
    {
        var iconStyle = new Style(typeof(System.Windows.Controls.Button));
        iconStyle.Setters.Add(new Setter(BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        iconStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        iconStyle.Setters.Add(new Setter(CursorProperty, System.Windows.Input.Cursors.Hand));
        Resources["IconButtonStyle"] = iconStyle;

        var rowStyle = new Style(typeof(System.Windows.Controls.Button));
        rowStyle.Setters.Add(new Setter(BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        rowStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, System.Windows.HorizontalAlignment.Stretch));
        rowStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));
        rowStyle.Setters.Add(new Setter(CursorProperty, System.Windows.Input.Cursors.Hand));
        Resources["MenuRowButtonStyle"] = rowStyle;
    }

    private static bool IsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int val && val == 0;
        }
        catch
        {
            return false;
        }
    }

    private System.Windows.Media.Brush SecondaryBrush() =>
        new SolidColorBrush(IsDarkTheme()
            ? System.Windows.Media.Color.FromRgb(170, 176, 184)
            : System.Windows.Media.Color.FromRgb(102, 108, 118));

    private static System.Windows.Media.Color ResolveTintColor(QuotaSnapshot snap)
    {
        if (snap.IsUnavailable) return System.Windows.Media.Colors.Gray;
        return snap.RemainingPercent switch
        {
            <= 20 => System.Windows.Media.Color.FromRgb(229, 72, 77),
            <= 45 => System.Windows.Media.Color.FromRgb(224, 168, 25),
            _ => System.Windows.Media.Color.FromRgb(23, 166, 115)
        };
    }

    private static string FormatWindow(string window) => window.ToLowerInvariant() switch
    {
        "5h" => "5 小时",
        "weekly" => "周",
        _ => window
    };

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        _store.NoteUserActivity();
        _store.Refresh(forceExternal: true);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e) => MorePopup.IsOpen = !MorePopup.IsOpen;
    private void OnLoginClick(object sender, RoutedEventArgs e) { MorePopup.IsOpen = false; _store.OpenCodexForLogin(); }
    private void OnToggleNotificationsClick(object sender, RoutedEventArgs e) => _store.ToggleNotifications();
    private void OnTogglePublicNewsClick(object sender, RoutedEventArgs e) { _store.TogglePublicNews(); RenderAll(); }
    private void OnToggleLaunchAtLoginClick(object sender, RoutedEventArgs e) => _store.ToggleLaunchAtLogin();
    private void OnToggleVoiceClick(object sender, RoutedEventArgs e) => _store.ToggleVoiceBroadcast();
    private void OnVoiceIntervalClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out var mins))
        {
            _store.SetVoiceBroadcastInterval(mins);
        }
    }
    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e) => _store.CopyDiagnostics();
    private void OnQuitClick(object sender, RoutedEventArgs e) => System.Windows.Application.Current.Shutdown();

    private void OnWorkBuddyActionClick(object sender, RoutedEventArgs e)
    {
        switch (_store.WorkBuddyStatus.Kind)
        {
            case WorkBuddyStatusKind.Disconnected:
                _store.ConnectWorkBuddy();
                break;
            default:
                _store.DisconnectWorkBuddy();
                break;
        }
    }

    private void OnHyperlinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.ToString()) { UseShellExecute = true });
        e.Handled = true;
    }
}
