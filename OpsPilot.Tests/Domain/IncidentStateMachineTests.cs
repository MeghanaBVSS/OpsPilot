
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;
using Xunit;

namespace OpsPilot.Tests.Domain;

public class IncidentStateMachineTests
{
    [Theory]
    [InlineData(IncidentStatus.Open,
        IncidentStatus.Acknowledged)]
    [InlineData(IncidentStatus.Acknowledged,
        IncidentStatus.Investigating)]
    [InlineData(IncidentStatus.Investigating,
        IncidentStatus.Identified)]
    [InlineData(IncidentStatus.Identified,
        IncidentStatus.Monitoring)]
    [InlineData(IncidentStatus.Monitoring,
        IncidentStatus.Resolved)]
    [InlineData(IncidentStatus.Resolved,
        IncidentStatus.Closed)]
    [InlineData(IncidentStatus.Monitoring,
        IncidentStatus.Investigating)]
    [InlineData(IncidentStatus.Identified,
        IncidentStatus.Investigating)]
    [InlineData(IncidentStatus.Investigating,
        IncidentStatus.Resolved)]
    [InlineData(IncidentStatus.Identified,
        IncidentStatus.Resolved)]
    public void CanTransition_ValidTransition_ReturnsTrue(
        IncidentStatus current,
        IncidentStatus next)
    {
        var result = IncidentStateMachine
            .CanTransition(current, next);

        Assert.True(result);
    }

    [Theory]
    [InlineData(IncidentStatus.Open,
        IncidentStatus.Closed)]
    [InlineData(IncidentStatus.Open,
        IncidentStatus.Monitoring)]
    [InlineData(IncidentStatus.Open,
        IncidentStatus.Resolved)]
    [InlineData(IncidentStatus.Closed,
        IncidentStatus.Open)]
    [InlineData(IncidentStatus.Resolved,
        IncidentStatus.Investigating)]
    [InlineData(IncidentStatus.Open,
        IncidentStatus.Open)]
    public void CanTransition_InvalidTransition_ReturnsFalse(
        IncidentStatus current,
        IncidentStatus next)
    {
        var result = IncidentStateMachine
            .CanTransition(current, next);

        Assert.False(result);
    }

    [Fact]
    public void ClosedIncident_HasNoAllowedTransitions()
    {
        var result = IncidentStateMachine
            .GetAllowedTransitions(IncidentStatus.Closed);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData(IncidentStatus.Open)]
    [InlineData(IncidentStatus.Acknowledged)]
    [InlineData(IncidentStatus.Investigating)]
    [InlineData(IncidentStatus.Identified)]
    [InlineData(IncidentStatus.Monitoring)]
    public void ActiveIncident_CanAutomaticallyResolve(
        IncidentStatus status)
    {
        Assert.True(
            IncidentStateMachine
                .CanAutomaticallyResolve(status));
    }

    [Theory]
    [InlineData(IncidentStatus.Resolved)]
    [InlineData(IncidentStatus.Closed)]
    public void InactiveIncident_CannotAutomaticallyResolve(
        IncidentStatus status)
    {
        Assert.False(
            IncidentStateMachine
                .CanAutomaticallyResolve(status));
    }

    [Fact]
    public void ClosedIncident_IsTerminal()
    {
        Assert.True(
            IncidentStateMachine
                .IsTerminal(IncidentStatus.Closed));
    }

    [Fact]
    public void ResolvedIncident_IsNotTerminal()
    {
        Assert.False(
            IncidentStateMachine
                .IsTerminal(IncidentStatus.Resolved));
    }
}
