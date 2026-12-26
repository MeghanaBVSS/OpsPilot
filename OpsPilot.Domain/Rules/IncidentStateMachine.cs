
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Rules;

public static class IncidentStateMachine
{
    private static readonly Dictionary<
        IncidentStatus, IncidentStatus[]> AllowedTransitions = new()
    {
        [IncidentStatus.Open] = new[]
        {
            IncidentStatus.Acknowledged
        },

        [IncidentStatus.Acknowledged] = new[]
        {
            IncidentStatus.Investigating
        },

        [IncidentStatus.Investigating] = new[]
        {
            IncidentStatus.Identified,
            IncidentStatus.Resolved
        },

        [IncidentStatus.Identified] = new[]
        {
            IncidentStatus.Monitoring,
            IncidentStatus.Investigating,
            IncidentStatus.Resolved
        },

        [IncidentStatus.Monitoring] = new[]
        {
            IncidentStatus.Resolved,
            IncidentStatus.Investigating
        },

        [IncidentStatus.Resolved] = new[]
        {
            IncidentStatus.Closed
        },

        [IncidentStatus.Closed] =
            Array.Empty<IncidentStatus>()
    };

    public static bool CanTransition(
        IncidentStatus currentStatus,
        IncidentStatus newStatus)
    {
        if (currentStatus == newStatus)
            return false;

        return AllowedTransitions.TryGetValue(
            currentStatus,
            out var allowedStatuses)
            && allowedStatuses.Contains(newStatus);
    }

    public static IReadOnlyList<IncidentStatus>
        GetAllowedTransitions(IncidentStatus currentStatus)
    {
        return AllowedTransitions.TryGetValue(
            currentStatus,
            out var allowedStatuses)
            ? Array.AsReadOnly(allowedStatuses)
            : Array.Empty<IncidentStatus>();
    }

    public static bool IsTerminal(
        IncidentStatus status)
    {
        return status == IncidentStatus.Closed;
    }

    public static bool IsActive(
        IncidentStatus status)
    {
        return Enum.IsDefined(status)
            && status != IncidentStatus.Resolved
            && status != IncidentStatus.Closed;
    }

    public static bool CanAutomaticallyResolve(
        IncidentStatus status)
    {
        return IsActive(status);
    }
}
