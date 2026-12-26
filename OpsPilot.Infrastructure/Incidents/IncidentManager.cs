using OpsPilot.Domain.Rules;
using OpsPilot.Application.Exceptions;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Incidents;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Incidents;

public class IncidentManager : IIncidentManager
{
    private readonly OpsPilotDbContext _context;

    public IncidentManager(OpsPilotDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<IncidentDto>> GetAllAsync(
        IncidentFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Clamp(
            filter.PageNumber, 1, 1000000);

        var pageSize = Math.Clamp(
            filter.PageSize, 1, 100);

        IQueryable<Incident> query =
            _context.Incidents.AsNoTracking();

        // Search by title or incident number
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();

            // The UI displays INC- plus the first eight hex digits after the date.
            // Keep collisions in the result and apply the filter before paging.
            var prefix = search.Length == 12 && search.StartsWith("INC-", StringComparison.OrdinalIgnoreCase)
                && search[4..].All(Uri.IsHexDigit)
                ? search[4..].ToUpperInvariant() : null;
            query = query.Where(x =>
                x.Title.Contains(search)
                || x.IncidentNumber.Contains(search)
                || (prefix != null && x.IncidentNumber.Length == 45
                    && x.IncidentNumber.StartsWith("INC-") && x.IncidentNumber.Substring(12, 1) == "-"
                    && x.IncidentNumber.Substring(13, 8).ToUpper() == prefix));
        }

        // Filter by incident status
        if (filter.Status.HasValue)
        {
            query = query.Where(x =>
                x.Status == filter.Status.Value);
        }

        // Filter by severity
        if (filter.Severity.HasValue)
        {
            query = query.Where(x =>
                x.Severity == filter.Severity.Value);
        }

        // Filter by affected service
        if (filter.ServiceId.HasValue)
        {
            query = query.Where(x =>
                x.ServiceId == filter.ServiceId.Value);
        }

        // Filter by assigned team
        if (!string.IsNullOrWhiteSpace(filter.AssignedTeam))
        {
            var team = filter.AssignedTeam.Trim();

            query = query.Where(x =>
                x.AssignedTeam == team);
        }

        // Filter by detection date
        if (filter.FromDate.HasValue)
        {
            query = query.Where(x =>
                x.DetectedAt >= filter.FromDate.Value);
        }

        if (filter.ToDate.HasValue)
        {
            query = query.Where(x =>
                x.DetectedAt <= filter.ToDate.Value);
        }

        // Filter automatic or manual incidents
        if (filter.IsAutomaticallyCreated.HasValue)
        {
            query = query.Where(x =>
                x.IsAutomaticallyCreated ==
                filter.IsAutomaticallyCreated.Value);
        }

        var totalCount = await query.CountAsync(
            cancellationToken);

        // Dynamic sorting
        IOrderedQueryable<Incident> sortedQuery =
            filter.SortBy?.ToLowerInvariant() switch
        {
            "severity" => filter.SortDescending
                ? query.OrderByDescending(x => x.Severity)
                : query.OrderBy(x => x.Severity),

            "status" => filter.SortDescending
                ? query.OrderByDescending(x => x.Status)
                : query.OrderBy(x => x.Status),

            "title" => filter.SortDescending
                ? query.OrderByDescending(x => x.Title)
                : query.OrderBy(x => x.Title),

            _ => filter.SortDescending
                ? query.OrderByDescending(x => x.DetectedAt)
                : query.OrderBy(x => x.DetectedAt)
        };

        var pagedQuery = sortedQuery
            .ThenBy(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize);

        var items = await ProjectIncidents(pagedQuery)
            .ToListAsync(cancellationToken);

        return new PagedResult<IncidentDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    public async Task<IncidentDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Incidents
            .AsNoTracking()
            .Where(x => x.Id == id);

        return await ProjectIncidents(query)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<List<IncidentTimelineDto>>
        GetTimelineAsync(
            Guid incidentId,
            CancellationToken cancellationToken = default)
    {
        return await _context.IncidentTimelines
            .AsNoTracking()
            .Where(x => x.IncidentId == incidentId)
            .OrderBy(x => x.OccurredAt)
            .ThenBy(x => x.Id)
            .Select(x => new IncidentTimelineDto
            {
                Id = x.Id,
                IncidentId = x.IncidentId,
                EventType = x.EventType,
                Description = x.Description,
                IsSystemGenerated = x.IsSystemGenerated,
                OccurredAt = x.OccurredAt
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<IncidentAlertDto>>
        GetAlertsAsync(
            Guid incidentId,
            CancellationToken cancellationToken = default)
    {
        return await _context.Alerts
            .AsNoTracking()
            .Where(x => x.IncidentId == incidentId)
            .OrderByDescending(x => x.LastOccurredAt)
            .Select(x => new IncidentAlertDto
            {
                Id = x.Id,
                ServiceId = x.ServiceId,
                IncidentId = x.IncidentId,
                Title = x.Title,
                Message = x.Message,
                Severity = x.Severity,
                Status = x.Status,
                Fingerprint = x.Fingerprint,
                OccurrenceCount = x.OccurrenceCount,
                FirstOccurredAt = x.FirstOccurredAt,
                LastOccurredAt = x.LastOccurredAt,
                ResolvedAt = x.ResolvedAt
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<IncidentStatisticsDto>
        GetStatisticsAsync(
            CancellationToken cancellationToken = default)
    {
        var incidents = _context.Incidents.AsNoTracking();

        var alerts = _context.Alerts.AsNoTracking();

        var totalIncidents = await incidents
            .CountAsync(cancellationToken);

        var activeIncidents = await incidents
            .CountAsync(x =>
                x.Status != IncidentStatus.Resolved
                && x.Status != IncidentStatus.Closed,
                cancellationToken);

        var resolvedIncidents = await incidents
            .CountAsync(x =>
                x.Status == IncidentStatus.Resolved
                || x.Status == IncidentStatus.Closed,
                cancellationToken);

        var criticalIncidents = await incidents
            .CountAsync(x =>
                x.Severity == IncidentSeverity.Critical,
                cancellationToken);

        var highSeverityIncidents = await incidents
            .CountAsync(x =>
                x.Severity == IncidentSeverity.High,
                cancellationToken);

        var automaticIncidents = await incidents
            .CountAsync(x =>
                x.IsAutomaticallyCreated,
                cancellationToken);

        var uniqueAlerts = await alerts
            .CountAsync(cancellationToken);

        var totalOccurrences = await alerts
            .SumAsync(
                x => (int?)x.OccurrenceCount,
                cancellationToken) ?? 0;

        var averageResolutionSeconds = await incidents
    .Where(x => x.ResolvedAt.HasValue)
    .AverageAsync(x =>
        (double?)EF.Functions.DateDiffSecond(
            x.DetectedAt,
            x.ResolvedAt),
        cancellationToken) ?? 0;

        var alertReduction = totalOccurrences > 0
            ? (1 - uniqueAlerts /
                (double)totalOccurrences) * 100
            : 0;

        return new IncidentStatisticsDto
        {
            TotalIncidents = totalIncidents,
            ActiveIncidents = activeIncidents,
            ResolvedIncidents = resolvedIncidents,
            CriticalIncidents = criticalIncidents,
            HighSeverityIncidents = highSeverityIncidents,
            AutomaticallyCreatedIncidents = automaticIncidents,
            UniqueAlerts = uniqueAlerts,
            TotalAlertOccurrences = totalOccurrences,
            AlertReductionPercentage =
                Math.Round(alertReduction, 2),
            AverageResolutionTimeMinutes =
                Math.Round(
                    averageResolutionSeconds / 60.0, 2)
        };
    }

public async Task<IncidentDto?> AcknowledgeAsync(
    Guid id,
    AcknowledgeIncidentDto request,
    CancellationToken cancellationToken = default)
{
    var incident = await _context.Incidents
        .FirstOrDefaultAsync(
            x => x.Id == id,
            cancellationToken);

    if (incident is null)
        return null;

    EnsureValidTransition(
        incident.Status,
        IncidentStatus.Acknowledged);

    incident.Status = IncidentStatus.Acknowledged;
    incident.UpdatedAt = DateTime.UtcNow;

    AddTimeline(
        incident.Id,
        "INCIDENT_ACKNOWLEDGED",
        request.Notes ?? "Incident acknowledged by engineer.");

    await _context.SaveChangesAsync(cancellationToken);

    return await GetByIdAsync(id, cancellationToken);
}

public async Task<IncidentDto?> AssignAsync(
    Guid id,
    AssignIncidentDto request,
    CancellationToken cancellationToken = default)
{
    var incident = await _context.Incidents
        .FirstOrDefaultAsync(
            x => x.Id == id,
            cancellationToken);

    if (incident is null)
        return null;

    if (!IncidentStateMachine.IsActive(incident.Status))
    {
        throw new IncidentConflictException(
            "Only active incidents can be assigned.");
    }

    var newTeam = request.AssignedTeam.Trim();

    if (newTeam.Length < 2)
    {
        throw new IncidentConflictException(
            "A valid engineering team is required.");
    }

    var previousTeam =
        incident.AssignedTeam ?? "Unassigned";

    incident.AssignedTeam = newTeam;
    incident.UpdatedAt = DateTime.UtcNow;

    var description =
        $"Assignment changed from {previousTeam} " +
        $"to {incident.AssignedTeam}.";

    if (!string.IsNullOrWhiteSpace(request.Notes))
    {
        description += $" Notes: {request.Notes}";
    }

    AddTimeline(
        incident.Id,
        "INCIDENT_ASSIGNED",
        description);

    await _context.SaveChangesAsync(cancellationToken);

    return await GetByIdAsync(id, cancellationToken);
}

public async Task<IncidentDto?> UpdateStatusAsync(
    Guid id,
    UpdateIncidentStatusDto request,
    CancellationToken cancellationToken = default)
{
    var incident = await _context.Incidents
        .FirstOrDefaultAsync(
            x => x.Id == id,
            cancellationToken);

    if (incident is null)
        return null;

    if (!request.Status.HasValue)
    {
        throw new IncidentConflictException(
            "Incident status is required.");
    }

    var newStatus = request.Status.Value;

    if (newStatus == IncidentStatus.Resolved)
    {
        throw new IncidentConflictException(
            "Use the resolve endpoint with resolution notes.");
    }

    var previousStatus = incident.Status;

    EnsureValidTransition(previousStatus, newStatus);

    incident.Status = newStatus;
    if (newStatus == IncidentStatus.Closed) incident.ClosedAt = DateTime.UtcNow;
    incident.UpdatedAt = DateTime.UtcNow;

    var description =
        $"Status changed from {previousStatus} to {newStatus}.";

    if (!string.IsNullOrWhiteSpace(request.Notes))
    {
        description += $" Notes: {request.Notes}";
    }

    AddTimeline(
        incident.Id,
        "STATUS_CHANGED",
        description);

    await _context.SaveChangesAsync(cancellationToken);

    return await GetByIdAsync(id, cancellationToken);
}

public async Task<IncidentDto?> ResolveAsync(
    Guid id,
    ResolveIncidentDto request,
    CancellationToken cancellationToken = default)
{
    var incident = await _context.Incidents
        .FirstOrDefaultAsync(
            x => x.Id == id,
            cancellationToken);

    if (incident is null)
        return null;

    EnsureValidTransition(
        incident.Status,
        IncidentStatus.Resolved);

    var resolutionNotes = request.ResolutionNotes.Trim();

    if (resolutionNotes.Length < 10)
    {
        throw new IncidentConflictException(
            "Resolution notes must contain at least 10 characters.");
    }

    var service = await _context.MonitoredServices
        .AsNoTracking()
        .FirstOrDefaultAsync(
            x => x.Id == incident.ServiceId,
            cancellationToken);

    if (incident.IsAutomaticallyCreated
        && service?.Status != ServiceStatus.Operational)
    {
        throw new IncidentConflictException(
            "The monitored service is not operational. " +
            "Restore the service before resolving the incident.");
    }

    var now = DateTime.UtcNow;

    incident.Status = IncidentStatus.Resolved;
    incident.ResolvedAt = now;
    incident.ResolutionNotes = resolutionNotes;
    incident.UpdatedAt = now;

    var alerts = await _context.Alerts
        .Where(x =>
            x.IncidentId == incident.Id
            && x.Status != AlertStatus.Resolved)
        .ToListAsync(cancellationToken);

    foreach (var alert in alerts)
    {
        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = now;
        alert.UpdatedAt = now;
    }

    AddTimeline(
        incident.Id,
        "INCIDENT_MANUALLY_RESOLVED",
        resolutionNotes);

    await _context.SaveChangesAsync(cancellationToken);

    return await GetByIdAsync(id, cancellationToken);
}

public async Task<IReadOnlyList<IncidentStatus>?>
    GetAllowedTransitionsAsync(
        Guid id,
        CancellationToken cancellationToken = default)
{
    var incident = await _context.Incidents
        .AsNoTracking()
        .FirstOrDefaultAsync(
            x => x.Id == id,
            cancellationToken);

    if (incident is null)
        return null;

    return IncidentStateMachine
        .GetAllowedTransitions(incident.Status);
}

private static void EnsureValidTransition(
    IncidentStatus currentStatus,
    IncidentStatus newStatus)
{
    if (!IncidentStateMachine.CanTransition(
        currentStatus,
        newStatus))
    {
        throw new IncidentConflictException(
            $"Invalid incident transition from " +
            $"{currentStatus} to {newStatus}.");
    }
}

private void AddTimeline(
    Guid incidentId,
    string eventType,
    string description)
{
    _context.IncidentTimelines.Add(
        new IncidentTimeline
        {
            IncidentId = incidentId,
            EventType = eventType,
            Description = description,
            IsSystemGenerated = false,
            OccurredAt = DateTime.UtcNow
        });
}


    private IQueryable<IncidentDto> ProjectIncidents(
        IQueryable<Incident> query)
    {
        return query.Select(x => new IncidentDto
        {
            Id = x.Id,
            IncidentNumber = x.IncidentNumber,
            ServiceId = x.ServiceId,

            ServiceName = _context.MonitoredServices
                .Where(s => s.Id == x.ServiceId)
                .Select(s => s.Name)
                .FirstOrDefault() ?? "Unknown",

            Title = x.Title,
            Description = x.Description,
            Severity = x.Severity,
            Status = x.Status,
            AssignedTeam = x.AssignedTeam,
            DetectedAt = x.DetectedAt,
            ResolvedAt = x.ResolvedAt,
            ResolutionNotes = x.ResolutionNotes,
            IsAutomaticallyCreated = x.IsAutomaticallyCreated,

            AlertCount = _context.Alerts
                .Count(a => a.IncidentId == x.Id),

            ResolutionTimeSeconds =
                x.ResolvedAt.HasValue
                    ? (long?)EF.Functions.DateDiffSecond(
                        x.DetectedAt,
                        x.ResolvedAt.Value)
                    : null
        });
    }
}
