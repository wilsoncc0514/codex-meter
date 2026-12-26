using System.Runtime.InteropServices;
using CodexMeter.Core.Services;
using Xunit;

namespace CodexMeter.Core.Tests;

public class MuseSettingsQueryTests
{
    private sealed class View : IMuseSettingsView
    {
        public long Now, Start;
        public int MenuAt, DialogAt, UsageAt, ExtraAt, ClosedAt;
        public int RestoreAt = int.MaxValue;
        public int Expands, Enters, Closes, Collapses;
        public int StaleEntries;
        public bool Busy;
        public readonly List<string> Logs = [];
        private long Age => Now - Start;
        public bool Safe() => Age < RestoreAt;
        public bool Expand() { Expands++; return !Busy; }
        public bool FindEntry()
        {
            if (StaleEntries-- > 0) throw new COMException(null, unchecked((int)0x80040201));
            return Age >= MenuAt;
        }
        public bool Enter() { Enters++; return true; }
        public bool FindSettings() => Age >= DialogAt;
        public MusePersonal? ReadUsage() => Age < UsageAt ? null :
            new MusePersonal(100 - Enters, "12月31日", Age >= ExtraAt ? "20亿 token" : null);
        public void Collapse() => Collapses++;
        public bool Close() { Closes++; return true; }
        public bool IsClosed() => Age >= ClosedAt;
        public MusePersonal? Run(bool minimized = true)
        {
            Start = Now;
            return new MuseSettingsQuery(this, Logs.Add, () => Now, ms => Now += ms).Run(minimized);
        }
    }

    [Fact]
    public void ThreeDelayedRoundsRequireFreshReadsAndOneActionPerStage()
    {
        var view = new View();
        foreach (var delay in new[] { 10000, 26000, 40000 })
        {
            view.MenuAt = delay / 3;
            view.DialogAt = delay;
            view.UsageAt = delay + 900;
            view.ExtraAt = delay + 1800;
            view.ClosedAt = delay + 7000;
            view.StaleEntries = 2;
            var reading = view.Run();
            Assert.Equal(new MusePersonal(100 - view.Enters, "12月31日", "20亿 token"), reading);
            Assert.InRange(view.Now - view.Start, view.ClosedAt, 55000);
            view.Now += 300000;
        }
        Assert.Equal((3, 3, 3, 0), (view.Expands, view.Enters, view.Closes, view.Collapses));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(700, 1, 0)]
    [InlineData(2000, 1, 1)]
    [InlineData(3300, 1, 1)]
    public void RestoringStopsFurtherActions(int restoreAt, int expands, int enters)
    {
        var view = new View { MenuAt = 1000, DialogAt = 3000, RestoreAt = restoreAt };
        Assert.Null(view.Run());
        Assert.Equal((expands, enters, 0, 0), (view.Expands, view.Enters, view.Closes, view.Collapses));
    }

    [Fact]
    public void NeverCollapsesAnExistingMenu()
    {
        var view = new View { Busy = true };
        Assert.Null(view.Run());
        Assert.Equal((0, 0, 0), (view.Enters, view.Closes, view.Collapses));
    }

    [Theory]
    [InlineData(25000, 0, 0, "设置菜单项超时", 1, 0)]
    [InlineData(17000, 45000, 0, "设置页超时", 0, 0)]
    [InlineData(17000, 40000, 51000, "用量超时", 0, 1)]
    public void FailureHasStageAndBoundedCleanup(int menu, int dialog, int usage, string stage,
        int collapses, int closes)
    {
        var view = new View { MenuAt = menu, DialogAt = dialog, UsageAt = usage, ClosedAt = int.MaxValue };
        Assert.Null(view.Run());
        Assert.Contains(view.Logs, line => line.StartsWith(stage));
        Assert.Equal((collapses, closes), (view.Collapses, view.Closes));
        Assert.True(view.Now < 56000);
    }

    [Fact]
    public void DelayedCloseDoesNotDestroyFreshReadingOrRetryTheClick()
    {
        var view = new View { ClosedAt = int.MaxValue, ExtraAt = int.MaxValue };
        Assert.Equal(new MusePersonal(99, "12月31日", null), view.Run());
        Assert.Contains(view.Logs, line => line.StartsWith("关闭设置超时"));
        Assert.Equal(1, view.Closes);
    }

    [Fact]
    public void VisibleManualRequestHasShorterTimeout()
    {
        var view = new View { MenuAt = 10000 };
        Assert.Null(view.Run(minimized: false));
        Assert.InRange(view.Now, 8000, 8500);
    }
}
