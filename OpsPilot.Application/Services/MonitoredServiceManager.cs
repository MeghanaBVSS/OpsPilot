
using OpsPilot.Application.DTOs.MonitoredServices;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.Services;

public class MonitoredServiceManager
    : IMonitoredServiceManager
{
    private readonly IMonitoredServiceRepository _repository;

    public MonitoredServiceManager(
        IMonitoredServiceRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<MonitoredServiceDto>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var services = await _repository
            .GetAllAsync(cancellationToken);

        return services.Select(MapToDto).ToList();
    }

    public async Task<MonitoredServiceDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var service = await _repository
            .GetByIdAsync(id, cancellationToken);

        return service is null
            ? null
            : MapToDto(service);
    }

    public async Task<MonitoredServiceDto> CreateAsync(
        CreateMonitoredServiceDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateConfiguration(dto);

        var name = dto.Name.Trim();
        var environment = dto.Environment.Trim();

        if (await _repository.ExistsAsync(
            name,
            environment,
            cancellationToken: cancellationToken))
        {
            throw new ConflictException(
                "A service with this name already exists " +
                "in the selected environment.");
        }

        var service = new MonitoredService
        {
            Name = name,
            Description = dto.Description?.Trim(),
            ServiceType = dto.ServiceType,
            Environment = environment,
            HealthCheckUrl = dto.HealthCheckUrl?.Trim(),
            CheckIntervalSeconds = dto.CheckIntervalSeconds,
            TimeoutSeconds = dto.TimeoutSeconds,
            FailureThreshold = dto.FailureThreshold,
            OwnerTeam = dto.OwnerTeam?.Trim(),
            Status = ServiceStatus.Unknown,
            IsActive = true
        };

        await _repository.AddAsync(
            service, cancellationToken);

        return MapToDto(service);
    }

    public async Task<MonitoredServiceDto?> UpdateAsync(
        Guid id,
        UpdateMonitoredServiceDto dto,
        CancellationToken cancellationToken = default)
    {
        var service = await _repository
            .GetByIdAsync(id, cancellationToken);

        if (service is null)
            return null;

        ValidateConfiguration(dto);

        var name = dto.Name.Trim();
        var environment = dto.Environment.Trim();

        if (await _repository.ExistsAsync(
            name,
            environment,
            id,
            cancellationToken))
        {
            throw new ConflictException(
                "Another service with this name already " +
                "exists in the selected environment.");
        }

        var monitoringChanged =
            service.HealthCheckUrl != dto.HealthCheckUrl?.Trim()
            || service.ServiceType != dto.ServiceType;

        service.Name = name;
        service.Description = dto.Description?.Trim();
        service.ServiceType = dto.ServiceType;
        service.Environment = environment;
        service.HealthCheckUrl = dto.HealthCheckUrl?.Trim();
        service.CheckIntervalSeconds = dto.CheckIntervalSeconds;
        service.TimeoutSeconds = dto.TimeoutSeconds;
        service.FailureThreshold = dto.FailureThreshold;
        service.OwnerTeam = dto.OwnerTeam?.Trim();
        service.UpdatedAt = DateTime.UtcNow;

        if (monitoringChanged)
        {
            service.Status = ServiceStatus.Unknown;
            service.LastCheckedAt = null;
            service.LastStatusChangedAt = DateTime.UtcNow;
        }

        await _repository.UpdateAsync(
            service, cancellationToken);

        return MapToDto(service);
    }

    public async Task<MonitoredServiceDto?> ToggleAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var service = await _repository
            .GetByIdAsync(id, cancellationToken);

        if (service is null)
            return null;

        service.IsActive = !service.IsActive;

        service.Status = service.IsActive
            ? ServiceStatus.Unknown
            : ServiceStatus.Maintenance;

        service.UpdatedAt = DateTime.UtcNow;
        service.LastStatusChangedAt = DateTime.UtcNow;

        if (service.IsActive)
            service.LastCheckedAt = null;

        await _repository.UpdateAsync(
            service, cancellationToken);

        return MapToDto(service);
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var service = await _repository
            .GetByIdAsync(id, cancellationToken);

        if (service is null)
            return false;

        if (await _repository.HasRelatedRecordsAsync(
            id, cancellationToken))
        {
            throw new ConflictException(
                "This service contains historical records. " +
                "Disable monitoring instead of deleting it.");
        }

        await _repository.DeleteAsync(
            service, cancellationToken);

        return true;
    }

    private static void ValidateConfiguration(
        CreateMonitoredServiceDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new BusinessRuleException(
                "Service name is required.");
        }

        if (string.IsNullOrWhiteSpace(dto.Environment))
        {
            throw new BusinessRuleException(
                "Environment is required.");
        }

        if (!Enum.IsDefined(dto.ServiceType))
        {
            throw new BusinessRuleException(
                "Invalid service type.");
        }

        if (dto.TimeoutSeconds > dto.CheckIntervalSeconds)
        {
            throw new BusinessRuleException(
                "Timeout cannot exceed the check interval.");
        }

        if (!string.IsNullOrWhiteSpace(dto.HealthCheckUrl))
        {
            if (!Uri.TryCreate(
                    dto.HealthCheckUrl,
                    UriKind.Absolute,
                    out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp
                    && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new BusinessRuleException(
                    "Health check URL must be a valid " +
                    "HTTP or HTTPS address without credentials.");
            }
        }
    }

    private static MonitoredServiceDto MapToDto(
        MonitoredService service)
    {
        return new MonitoredServiceDto
        {
            Id = service.Id,
            Name = service.Name,
            Description = service.Description,
            ServiceType = service.ServiceType,
            Environment = service.Environment,
            HealthCheckUrl = service.HealthCheckUrl,
            Status = service.Status,
            CheckIntervalSeconds = service.CheckIntervalSeconds,
            TimeoutSeconds = service.TimeoutSeconds,
            FailureThreshold = service.FailureThreshold,
            IsActive = service.IsActive,
            OwnerTeam = service.OwnerTeam,
            LastCheckedAt = service.LastCheckedAt,
            LastStatusChangedAt = service.LastStatusChangedAt,
            CreatedAt = service.CreatedAt,
            UpdatedAt = service.UpdatedAt
        };
    }
}
