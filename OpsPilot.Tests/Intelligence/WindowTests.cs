using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Exceptions;

namespace OpsPilot.Tests.Intelligence;

public class WindowTests
{
    [Fact]
    public void DefaultsToPreviousDayAndRespectsOffsets()
    {
        var end = new DateTimeOffset(2026, 1, 2, 5, 30, 0, TimeSpan.FromHours(5.5));
        var query = new PatternQuery { ToDate = end };
        Assert.Equal((end.UtcDateTime.AddDays(-1), end.UtcDateTime), query.Bounds(DateTime.UtcNow));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(91)]
    public void RejectsInvalidWindows(int days)
    {
        var now = DateTimeOffset.UtcNow;
        var query = new TrendQuery { FromDate = now.AddDays(-days), ToDate = now };
        Assert.Throws<BusinessRuleException>(() => query.Bounds(now.UtcDateTime));
    }
}
