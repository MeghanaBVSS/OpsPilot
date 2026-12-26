using System.Text.Json.Serialization;

namespace OpsPilot.Application.Realtime;

[JsonConverter(typeof(JsonStringEnumConverter<OperationType>))]
public enum OperationType
{
    HealthCheckCompleted, ServiceHealthChanged, ServiceChanged,
    IncidentCreated, IncidentStatusChanged, IncidentAssigned, IncidentResolved,
    AlertCreated, AlertOccurrenceUpdated, ErrorActivity, AnomalyDetected,
    RootCauseCompleted, SimulatorModeChanged
}

// Only stable identifiers, enum labels and aggregate counts cross this boundary.
public sealed record OperationEvent(OperationType Type, Guid? ServiceId = null,
    Guid? IncidentId = null, Guid? ResourceId = null, string? Status = null,
    string? Severity = null, long? Count = null)
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

public interface IOperationsPublisher
{
    void Publish(IReadOnlyList<OperationEvent> events);
}
