
using System.Diagnostics;
using OpsPilot.Application.DTOs.Monitoring;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Infrastructure.Monitoring;

public class HttpHealthCheckExecutor
    : IHealthCheckExecutor
{
    private readonly HttpClient _httpClient;

    private const int SlowResponseThresholdMs = 2000;

    public HttpHealthCheckExecutor(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<HealthCheckResult> ExecuteAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default)
    {
        var result = new HealthCheckResult
        {
            CheckedAt = DateTime.UtcNow
        };

        // Only the composition root chooses the target. A service record cannot select another host.
        var endpoint = _httpClient.BaseAddress?.AbsoluteUri switch
        {
            "http://simulator:17001/" => "http://simulator:17001/health",
            "http://localhost:17001/" => "http://localhost:17001/health",
            null => "http://localhost:7001/health",
            _ => null
        };
        if (!Uri.TryCreate(
                service.HealthCheckUrl,
                UriKind.Absolute,
                out var uri)
            || endpoint == null || uri.AbsoluteUri != endpoint
            || uri.OriginalString.Contains('\\') || !string.IsNullOrEmpty(uri.UserInfo))
        {
            result.IsSuccessful = false;
            result.Status = ServiceStatus.Unknown;
            result.ErrorMessage =
                "Health check endpoint is not permitted.";

            return result;
        }

        using var timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeoutCts.CancelAfter(
            TimeSpan.FromSeconds(service.TimeoutSeconds));

        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var response = await _httpClient.GetAsync(
                new Uri(endpoint),
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);

            stopwatch.Stop();

            result.ResponseTimeMs =
                stopwatch.ElapsedMilliseconds;

            result.HttpStatusCode =
                (int)response.StatusCode;

            result.IsSuccessful =
                response.IsSuccessStatusCode;

            if (!response.IsSuccessStatusCode)
            {
                result.Status = ServiceStatus.Down;

                result.ErrorMessage =
                    $"HTTP {(int)response.StatusCode}";
            }
            else if (result.ResponseTimeMs
                     >= SlowResponseThresholdMs)
            {
                result.Status = ServiceStatus.Degraded;
            }
            else
            {
                result.Status = ServiceStatus.Operational;
            }
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            result.IsSuccessful = false;
            result.Status = ServiceStatus.Down;
            result.ErrorMessage = "Health check timed out.";
        }
        catch (HttpRequestException)
        {
            result.IsSuccessful = false;
            result.Status = ServiceStatus.Down;
            result.ErrorMessage = "Service is unreachable.";
        }
        finally
        {
            stopwatch.Stop();

            result.ResponseTimeMs =
                stopwatch.ElapsedMilliseconds;
        }

        return result;
    }
}
