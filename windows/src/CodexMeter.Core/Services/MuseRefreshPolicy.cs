namespace CodexMeter.Core.Services;

public static class MuseRefreshPolicy
{
    // A background window may still be visible, including on another display.
    public static bool MayOpenSettings(bool manual, bool minimized, bool background) =>
        manual || (minimized && background);
}
