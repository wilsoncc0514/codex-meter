using CodexMeter.Core.Layout;
using Xunit;

namespace CodexMeter.Core.Tests;

public sealed class TaskbarPlacementCalculatorTests
{
    private static readonly RectBox Taskbar = new(0, 1032, 1920, 1080);

    [Fact]
    public void PlacesPillImmediatelyLeftOfClockTrayArea()
    {
        var result = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1680, 1032, 1920, 1080),
            OccupiedSpans: [new HorizontalSpan(760, 1160)],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30,
            Margin: 6
        ));

        Assert.True(result.IsVisible);
        Assert.False(result.IsCompact);
        Assert.Equal(112, result.Width);
        Assert.Equal(1680 - 6 - 112, result.Left);
        Assert.Equal(1032 + (48 - 30) / 2.0, result.Top);
    }

    [Fact]
    public void ShiftsLeftWhenSystemTrayExpands()
    {
        var initial = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1720, 1032, 1920, 1080),
            OccupiedSpans: [new HorizontalSpan(760, 1160)],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30
        ));

        var expandedTray = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1640, 1032, 1920, 1080),
            OccupiedSpans: [new HorizontalSpan(760, 1160)],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30
        ));

        Assert.True(expandedTray.IsVisible);
        Assert.True(expandedTray.Left < initial.Left);
        Assert.Equal(1640 - 6 - 112, expandedTray.Left);
    }

    [Fact]
    public void YieldsToLeftSideOfCenteredIconsWhenRightGapIsTooNarrow()
    {
        // Centered icons expanded close to the tray, leaving < PreferredWidth on the right,
        // while plenty of room remains on the left of the centered icons.
        var result = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1680, 1032, 1920, 1080),
            OccupiedSpans: [new HorizontalSpan(0, 140), new HorizontalSpan(660, 1600)],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30,
            Margin: 6
        ));

        Assert.True(result.IsVisible);
        Assert.False(result.IsCompact);
        Assert.Equal(660 - 6 - 112, result.Left);
    }

    [Fact]
    public void CompactsWidthWhenOnlyNarrowGapFitsBetweenMinAndPreferred()
    {
        var result = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1680, 1032, 1920, 1080),
            OccupiedSpans: [new HorizontalSpan(0, 1580)],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30,
            Margin: 6
        ));

        Assert.True(result.IsVisible);
        Assert.True(result.IsCompact);
        Assert.Equal(1680 - 6 - (1580 + 6), result.Width);
        Assert.Equal(1580 + 6, result.Left);
    }

    [Fact]
    public void HidesWhenAnotherAppIsFullscreenOrAutoHideCollapsed()
    {
        var fullscreen = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1680, 1032, 1920, 1080),
            OccupiedSpans: [],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30,
            IsOtherAppFullscreen: true
        ));
        Assert.False(fullscreen.IsVisible);

        var autoHidden = TaskbarPlacementCalculator.Compute(new TaskbarLayoutInput(
            TaskbarRect: Taskbar,
            TrayRect: new RectBox(1680, 1032, 1920, 1080),
            OccupiedSpans: [],
            PreferredWidth: 112,
            MinWidth: 70,
            PillHeight: 30,
            IsAutoHideHidden: true
        ));
        Assert.False(autoHidden.IsVisible);
    }
}
