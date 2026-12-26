using OpsPilot.Application.Services;

namespace OpsPilot.Tests.Intelligence;

public class AnomalyTests
{
    [Fact]
    public void SpikeUsesComparableIntervalsAndExcludesGaps()
    {
        var result = AnomalyDetector.Evaluate(11, [1, null, 2, 3], 5, 3);
        Assert.True(result.IsAnomaly);
        Assert.Equal(3, result.AvailableWindows);
        Assert.Equal(2d, result.Expected);
        Assert.Equal(0.8165, result.StandardDeviation);
        Assert.Equal(9d, result.Score);
        Assert.Contains("Potential", result.Explanation);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(5, true)]
    public void ZeroVarianceRespectsMinimum(long observed, bool anomaly)
    {
        var result = AnomalyDetector.Evaluate(observed, [0,0,0], 5, 2);
        Assert.Equal(anomaly, result.IsAnomaly);
        Assert.Equal((double)observed, result.Score);
        Assert.Equal(0d, result.StandardDeviation);
    }

    [Fact]
    public void MissingRecentOrSparseBaselineIsNotEvidenceOfSpike()
    {
        Assert.Null(AnomalyDetector.Evaluate(null, [1,2,3], 1, 1).Observed);
        Assert.Null(AnomalyDetector.Evaluate(100, [1,null,2], 1, 1).Score);
        Assert.Null(AnomalyDetector.Evaluate(100, [1,2,3,null,null,null,null], 1, 1).Expected);
    }

    [Fact]
    public void HighVarianceAndDropsDoNotTrigger()
    {
        Assert.False(AnomalyDetector.Evaluate(20, [0,20,0,20], 1, 3).IsAnomaly);
        Assert.Equal(0d, AnomalyDetector.Evaluate(1, [10,11,12], 1, 3).Score);
    }
}
