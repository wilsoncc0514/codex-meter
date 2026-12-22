namespace CodexMeter.Core.Layout;

public readonly record struct RectBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Math.Max(0, Right - Left);
    public double Height => Math.Max(0, Bottom - Top);
}

public readonly record struct HorizontalSpan(double Left, double Right)
{
    public double Width => Math.Max(0, Right - Left);
}

public sealed record TaskbarLayoutInput(
    RectBox TaskbarRect,
    RectBox TrayRect,
    IReadOnlyList<HorizontalSpan> OccupiedSpans,
    double PreferredWidth,
    double MinWidth,
    double PillHeight,
    double Margin = 6,
    bool IsAutoHideHidden = false,
    bool IsOtherAppFullscreen = false
);

public sealed record TaskbarPlacementResult(
    bool IsVisible,
    double Left,
    double Top,
    double Width,
    double Height,
    bool IsCompact
);

/// <summary>
/// Places the quota pill near the Windows taskbar clock/tray area and yields space
/// whenever system tray icons or taskbar buttons expand into its slot.
/// </summary>
public static class TaskbarPlacementCalculator
{
    public static TaskbarPlacementResult Compute(TaskbarLayoutInput input)
    {
        if (input.IsOtherAppFullscreen ||
            input.IsAutoHideHidden ||
            input.TaskbarRect.Width <= 0 ||
            input.TaskbarRect.Height <= 0 ||
            input.PreferredWidth <= 0 ||
            input.MinWidth <= 0 ||
            input.PillHeight <= 0)
        {
            return new TaskbarPlacementResult(false, 0, 0, 0, 0, false);
        }

        var taskbar = input.TaskbarRect;
        var tray = input.TrayRect;
        var margin = Math.Max(0, input.Margin);

        // Vertical taskbar fallback (left or right edge).
        if (taskbar.Height > taskbar.Width)
        {
            var vWidth = Math.Min(input.PreferredWidth, Math.Max(0, taskbar.Width - margin * 2));
            if (vWidth < input.MinWidth)
                return new TaskbarPlacementResult(false, 0, 0, 0, 0, false);

            var vLeft = taskbar.Left + (taskbar.Width - vWidth) / 2.0;
            var vBottomLimit = tray.Height > 0 ? tray.Top - margin : taskbar.Bottom - margin;
            var vTop = vBottomLimit - input.PillHeight;
            if (vTop < taskbar.Top + margin)
                return new TaskbarPlacementResult(false, 0, 0, 0, 0, false);

            return new TaskbarPlacementResult(true, vLeft, vTop, vWidth, input.PillHeight, vWidth < input.PreferredWidth);
        }

        // Horizontal taskbar (bottom or top): anchor right beside the clock / TrayNotifyWnd.
        var minLeft = taskbar.Left + margin;
        var rightLimit = (tray.Width > 0 ? tray.Left : taskbar.Right) - margin;
        if (rightLimit - minLeft < input.MinWidth)
        {
            return new TaskbarPlacementResult(false, 0, 0, 0, 0, false);
        }

        var mergedObstacles = MergeSpans(input.OccupiedSpans, minLeft, rightLimit);
        var freeGaps = ComputeFreeGaps(minLeft, rightLimit, mergedObstacles, margin);

        // Prefer the rightmost free gap nearest to the clock/tray.
        for (var i = freeGaps.Count - 1; i >= 0; i--)
        {
            var gap = freeGaps[i];
            if (gap.Width >= input.PreferredWidth)
            {
                var left = gap.Right - input.PreferredWidth;
                var top = taskbar.Top + (taskbar.Height - input.PillHeight) / 2.0;
                return new TaskbarPlacementResult(true, left, top, input.PreferredWidth, input.PillHeight, false);
            }
        }

        // If no gap fits PreferredWidth, compact into the rightmost gap that fits >= MinWidth.
        for (var i = freeGaps.Count - 1; i >= 0; i--)
        {
            var gap = freeGaps[i];
            if (gap.Width >= input.MinWidth)
            {
                var width = gap.Width;
                var left = gap.Right - width;
                var top = taskbar.Top + (taskbar.Height - input.PillHeight) / 2.0;
                return new TaskbarPlacementResult(true, left, top, width, input.PillHeight, true);
            }
        }

        return new TaskbarPlacementResult(false, 0, 0, 0, 0, false);
    }

    private static List<HorizontalSpan> MergeSpans(
        IReadOnlyList<HorizontalSpan> spans,
        double minLeft,
        double maxRight)
    {
        var clipped = spans
            .Select(s => new HorizontalSpan(Math.Max(minLeft, s.Left), Math.Min(maxRight, s.Right)))
            .Where(s => s.Right > s.Left)
            .OrderBy(s => s.Left)
            .ThenBy(s => s.Right)
            .ToList();

        var merged = new List<HorizontalSpan>();
        foreach (var span in clipped)
        {
            if (merged.Count == 0 || span.Left > merged[^1].Right)
            {
                merged.Add(span);
            }
            else
            {
                merged[^1] = new HorizontalSpan(merged[^1].Left, Math.Max(merged[^1].Right, span.Right));
            }
        }
        return merged;
    }

    private static List<HorizontalSpan> ComputeFreeGaps(
        double minLeft,
        double maxRight,
        List<HorizontalSpan> obstacles,
        double margin)
    {
        var gaps = new List<HorizontalSpan>();
        var cursor = minLeft;

        foreach (var obs in obstacles)
        {
            var gapRight = obs.Left - margin;
            if (gapRight > cursor)
            {
                gaps.Add(new HorizontalSpan(cursor, gapRight));
            }
            cursor = Math.Max(cursor, obs.Right + margin);
        }

        if (maxRight > cursor)
        {
            gaps.Add(new HorizontalSpan(cursor, maxRight));
        }

        return gaps;
    }
}
