
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Logs;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Utilities;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;
using LogLevel = OpsPilot.Domain.Enums.LogLevel;

namespace OpsPilot.Infrastructure.Logs;

public class LogManager : ILogManager
{
    private readonly OpsPilotDbContext _context;

    public LogManager(OpsPilotDbContext context)
    {
        _context = context;
    }

    // Single log ingestion
    public async Task<ApplicationLogDto> CreateAsync(
        CreateLogDto request,
        CancellationToken cancellationToken = default)
    {
        ValidateLog(request);

        var service = await _context.MonitoredServices
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == request.ServiceId,
                cancellationToken);

        if (service is null)
        {
            throw new LogValidationException(
                "The specified service does not exist.");
        }

        var log = MapToEntity(request);

        _context.ApplicationLogs.Add(log);

        await _context.SaveChangesAsync(cancellationToken);

        return MapToDto(log, service.Name);
    }

    // Batch log ingestion
    public async Task<int> CreateBatchAsync(
        BatchLogDto request,
        CancellationToken cancellationToken = default)
    {
        if (request?.Logs is null
            || request.Logs.Count == 0)
        {
            throw new LogValidationException(
                "At least one log is required.");
        }

        if (request.Logs.Count > 500)
        {
            throw new LogValidationException(
                "A maximum of 500 logs is allowed per batch.");
        }

        foreach (var log in request.Logs)
        {
            ValidateLog(log);
        }

        var serviceIds = request.Logs
            .Select(x => x.ServiceId)
            .Distinct()
            .ToList();

        var existingServiceIds =
            await _context.MonitoredServices
                .AsNoTracking()
                .Where(x => serviceIds.Contains(x.Id))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

        var invalidServiceIds = serviceIds
            .Except(existingServiceIds)
            .ToList();

        if (invalidServiceIds.Count > 0)
        {
            throw new LogValidationException(
                $"Invalid service IDs: " +
                string.Join(", ", invalidServiceIds));
        }

        var logs = request.Logs
            .Select(MapToEntity)
            .ToList();

        _context.ApplicationLogs.AddRange(logs);

        await _context.SaveChangesAsync(cancellationToken);

        return logs.Count;
    }

    // Filtering, searching and pagination
    public async Task<PagedResult<ApplicationLogDto>>
        GetAllAsync(
            LogFilterDto filter,
            CancellationToken cancellationToken = default)
    {
        DateTime? fromUtc = filter.FromDate is DateTime from ? NormalizeUtc(from) : null;
        DateTime? toUtc = filter.ToDate is DateTime to ? NormalizeUtc(to) : null;
        if (fromUtc > toUtc)
        {
            throw new LogValidationException(
                "FromDate cannot be after ToDate.");
        }

        if ((filter.Level.HasValue
             && !Enum.IsDefined(filter.Level.Value))
            || (filter.MinimumLevel.HasValue
                && !Enum.IsDefined(filter.MinimumLevel.Value)))
        {
            throw new LogValidationException(
                "Invalid log level.");
        }

        var query = _context.ApplicationLogs
            .AsNoTracking()
            .AsQueryable();

        if (filter.ServiceId.HasValue)
        {
            query = query.Where(
                x => x.ServiceId == filter.ServiceId.Value);
        }

        if (filter.Level.HasValue)
        {
            query = query.Where(
                x => x.Level == filter.Level.Value);
        }

        if (filter.MinimumLevel.HasValue)
        {
            query = query.Where(
                x => (int)x.Level >=
                     (int)filter.MinimumLevel.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();

            query = query.Where(x =>
                x.Message.Contains(search)
                || (x.Exception != null
                    && x.Exception.Contains(search))
                || (x.Source != null
                    && x.Source.Contains(search))
                || x.Service.Name.Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            query = query.Where(
                x => x.Source == filter.Source.Trim());
        }

        if (!string.IsNullOrWhiteSpace(filter.TraceId))
        {
            query = query.Where(
                x => x.TraceId == filter.TraceId.Trim());
        }

        if (!string.IsNullOrWhiteSpace(
                filter.CorrelationId))
        {
            query = query.Where(
                x => x.CorrelationId ==
                     filter.CorrelationId.Trim());
        }

        if (fromUtc.HasValue)
        {
            query = query.Where(
                x => x.LoggedAt >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            query = query.Where(
                x => x.LoggedAt <= toUtc.Value);
        }

        if (filter.HasException.HasValue)
        {
            if (filter.HasException.Value)
            {
                query = query.Where(
                    x => x.Exception != null
                         && x.Exception != "");
            }
            else
            {
                query = query.Where(
                    x => x.Exception == null
                         || x.Exception == "");
            }
        }

        var totalCount = await query.CountAsync(
            cancellationToken);

        var pageNumber = Math.Clamp(
            filter.PageNumber, 1, 1000000);

        var pageSize = Math.Clamp(
            filter.PageSize, 1, 100);

        var sortBy = filter.SortBy?
            .Trim()
            .ToLowerInvariant();

        IOrderedQueryable<ApplicationLog> orderedQuery =
            sortBy switch
            {
                "level" => filter.SortDescending
                    ? query.OrderByDescending(x => x.Level)
                    : query.OrderBy(x => x.Level),

                "servicename" => filter.SortDescending
                    ? query.OrderByDescending(
                        x => x.Service.Name)
                    : query.OrderBy(
                        x => x.Service.Name),

                "source" => filter.SortDescending
                    ? query.OrderByDescending(x => x.Source)
                    : query.OrderBy(x => x.Source),

                _ => filter.SortDescending
                    ? query.OrderByDescending(x => x.LoggedAt)
                    : query.OrderBy(x => x.LoggedAt)
            };

        var items = await ProjectLogs(
                orderedQuery
                    .ThenBy(x => x.Id)
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<ApplicationLogDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    // Retrieve an individual log
    public async Task<ApplicationLogDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return await ProjectLogs(
                _context.ApplicationLogs
                    .AsNoTracking()
                    .Where(x => x.Id == id))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Distributed request correlation
    public async Task<PagedResult<ApplicationLogDto>>
        GetByCorrelationIdAsync(
            string correlationId,
            int pageNumber = 1,
            int pageSize = 100,
            CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            throw new LogValidationException(
                "Correlation ID is required.");
        }

        var filter = new LogFilterDto
        {
            CorrelationId = correlationId.Trim(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            SortBy = "LoggedAt",
            SortDescending = false
        };

        return await GetAllAsync(
            filter,
            cancellationToken);
    }

    // Log severity and volume analytics
    public async Task<LogStatisticsDto>
        GetStatisticsAsync(
            CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var lastHour = now.AddHours(-1);
        var last24Hours = now.AddHours(-24);

        var query = _context.ApplicationLogs
            .AsNoTracking();

        var statistics = await query
            .GroupBy(x => 1)
            .Select(group => new LogStatisticsDto
            {
                TotalLogs = group.LongCount(),

                TraceLogs = group.LongCount(
                    x => x.Level == LogLevel.Trace),

                DebugLogs = group.LongCount(
                    x => x.Level == LogLevel.Debug),

                InformationLogs = group.LongCount(
                    x => x.Level == LogLevel.Information),

                WarningLogs = group.LongCount(
                    x => x.Level == LogLevel.Warning),

                ErrorLogs = group.LongCount(
                    x => x.Level == LogLevel.Error),

                CriticalLogs = group.LongCount(
                    x => x.Level == LogLevel.Critical),

                LogsWithExceptions = group.LongCount(
                    x => x.Exception != null
                         && x.Exception != ""),

                LogsLastHour = group.LongCount(
                    x => x.LoggedAt >= lastHour
                         && x.LoggedAt <= now),

                LogsLast24Hours = group.LongCount(
                    x => x.LoggedAt >= last24Hours
                         && x.LoggedAt <= now)
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? new LogStatisticsDto();

        statistics.UniqueServices = await query
            .Select(x => x.ServiceId)
            .Distinct()
            .CountAsync(cancellationToken);

        statistics.UniqueCorrelationIds = await query
            .Where(x => x.CorrelationId != null
                        && x.CorrelationId != "")
            .Select(x => x.CorrelationId)
            .Distinct()
            .CountAsync(cancellationToken);

        statistics.ErrorRatePercentage =
            statistics.TotalLogs == 0
                ? 0
                : Math.Round(
                    (statistics.ErrorLogs
                     + statistics.CriticalLogs)
                    * 100.0 / statistics.TotalLogs,
                    2);

        return statistics;
    }

    // Validate incoming logs
    private static void ValidateLog(
        CreateLogDto request)
    {
        if (request is null)
        {
            throw new LogValidationException(
                "Log cannot be null.");
        }

        var validationResults =
            new List<ValidationResult>();

        var validationContext =
            new ValidationContext(request);

        if (!Validator.TryValidateObject(
                request,
                validationContext,
                validationResults,
                validateAllProperties: true))
        {
            throw new LogValidationException(
                string.Join("; ",
                    validationResults.Select(
                        x => x.ErrorMessage)));
        }

        if (request.ServiceId == Guid.Empty)
        {
            throw new LogValidationException(
                "A valid ServiceId is required.");
        }

        if (!request.Level.HasValue
            || !Enum.IsDefined(request.Level.Value))
        {
            throw new LogValidationException(
                "A valid log level is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            throw new LogValidationException(
                "Log message cannot be empty.");
        }

        if (request.LoggedAt.HasValue
            && NormalizeUtc(request.LoggedAt.Value)
                > DateTime.UtcNow.AddMinutes(5))
        {
            throw new LogValidationException(
                "Log timestamp cannot be more than " +
                "five minutes in the future.");
        }

        if (!string.IsNullOrWhiteSpace(
                request.MetadataJson))
        {
            try
            {
                using var document = JsonDocument.Parse(
                    request.MetadataJson);

                if (document.RootElement.ValueKind
                    != JsonValueKind.Object)
                {
                    throw new LogValidationException(
                        "MetadataJson must be a JSON object.");
                }
            }
            catch (JsonException)
            {
                throw new LogValidationException(
                    "MetadataJson contains invalid JSON.");
            }
        }
    }

    // Convert timestamps to UTC
    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,

            DateTimeKind.Local =>
                value.ToUniversalTime(),

            _ => DateTime.SpecifyKind(
                value, DateTimeKind.Utc)
        };
    }

    private static string? NormalizeOptional(
        string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    // Convert incoming DTO into database entity
    private static ApplicationLog MapToEntity(
        CreateLogDto request)
    {
        var log = new ApplicationLog
        {
            ServiceId = request.ServiceId,
            Level = request.Level!.Value,
            Message = request.Message.Trim(),
            Exception = NormalizeOptional(request.Exception),
            StackTrace = NormalizeOptional(request.StackTrace),
            Source = NormalizeOptional(request.Source),
            TraceId = NormalizeOptional(request.TraceId),
            CorrelationId =
                NormalizeOptional(request.CorrelationId),
            MetadataJson =
                NormalizeOptional(request.MetadataJson),
            LoggedAt = request.LoggedAt.HasValue
                ? NormalizeUtc(request.LoggedAt.Value)
                : DateTime.UtcNow
        };
        if (log.Level >= LogLevel.Error)
            log.ErrorFingerprint = ErrorFingerprint.Generate(log.ServiceId, log.Message, log.Exception, log.Source);
        return log;
    }

    // Map a saved entity into a response DTO
    private static ApplicationLogDto MapToDto(
        ApplicationLog log,
        string serviceName)
    {
        return new ApplicationLogDto
        {
            Id = log.Id,
            ServiceId = log.ServiceId,
            ServiceName = serviceName,
            Level = log.Level,
            Message = log.Message,
            Exception = log.Exception,
            StackTrace = log.StackTrace,
            Source = log.Source,
            TraceId = log.TraceId,
            CorrelationId = log.CorrelationId,
            MetadataJson = log.MetadataJson,
            LoggedAt = log.LoggedAt
        };
    }

    // SQL-level DTO projection
    private static IQueryable<ApplicationLogDto>
        ProjectLogs(IQueryable<ApplicationLog> query)
    {
        return query.Select(x => new ApplicationLogDto
        {
            Id = x.Id,
            ServiceId = x.ServiceId,
            ServiceName = x.Service.Name,
            Level = x.Level,
            Message = x.Message,
            Exception = x.Exception,
            StackTrace = x.StackTrace,
            Source = x.Source,
            TraceId = x.TraceId,
            CorrelationId = x.CorrelationId,
            MetadataJson = x.MetadataJson,
            LoggedAt = x.LoggedAt
        });
    }
}
