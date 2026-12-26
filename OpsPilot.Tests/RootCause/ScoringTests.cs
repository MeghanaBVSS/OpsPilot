using OpsPilot.Application.Services.RootCause;

namespace OpsPilot.Tests.RootCause;

public class ScoringTests
{
    [Fact]
    public void WeightedContributionsSumToScoreWithoutRedistributingMissingWeight()
    {
        var score = EvidenceScorer.Calculate(new(1, .8m, .75m, null, .5m, 1), new());
        Assert.Equal(70, score.Total);
        Assert.Equal(85, score.CoveragePercent);
        Assert.Equal([25m,20m,15m,0m,5m,5m], score.Factors.Select(f => f.Contribution));
        Assert.Null(score.Factors[3].Value);
    }

    [Fact]
    public void EmptyEvidenceAndPerfectEvidenceBoundScores()
    {
        var empty = EvidenceScorer.Calculate(new(null,null,null,null,null,null), new());
        Assert.Equal(0, empty.Total);
        Assert.Equal(0, empty.CoveragePercent);
        Assert.Equal(100, EvidenceScorer.Calculate(new(1,1,1,1,1,1), new()).Total);
        Assert.Throws<ArgumentOutOfRangeException>(() => EvidenceScorer.Calculate(new(2,0,0,0,0,0), new()));
    }

    [Theory]
    [InlineData(-1, 51)]
    [InlineData(25, 24)]
    [InlineData(75, 25)]
    public void InvalidWeightsAreRejected(int timing, int dependency) =>
        Assert.Throws<ArgumentException>(() => new ScoreWeights { Timing = timing, Dependency = dependency }.Validate());

    [Fact]
    public void CustomWeightsApply()
    {
        var weights = new ScoreWeights { Timing = 5, Severity = 40 };
        Assert.Equal(40, EvidenceScorer.Calculate(new(null,null,1,null,null,null), weights).Total);
    }
}
