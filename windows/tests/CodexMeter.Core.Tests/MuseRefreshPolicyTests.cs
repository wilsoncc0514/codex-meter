using CodexMeter.Core.Services;
using Xunit;

namespace CodexMeter.Core.Tests;

public class MuseRefreshPolicyTests
{
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, true)]
    public void NavigationRequiresAnExplicitClickOrBackgroundMinimization(
        bool manual, bool minimized, bool background, bool expected) =>
        Assert.Equal(expected, MuseRefreshPolicy.MayOpenSettings(manual, minimized, background));
}
