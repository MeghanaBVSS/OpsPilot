using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using OpsPilot.API.Security;
using OpsPilot.Application.Realtime;

namespace OpsPilot.API.Realtime;

public interface IOperationsClient
{
    Task Operations(OperationEvent[] events);
}

public enum Audience { Dashboard, Operations, LocalAdmin }

public sealed record Subscriber(string ConnectionId, Guid SessionId, string UserId,
    DateTimeOffset Expires, Audience Audience, Action Disconnect);

public sealed class Subscribers
{
    internal ConcurrentDictionary<string, Subscriber> Active { get; } = new();

    public static Audience Required(OperationType type) => type switch
    {
        OperationType.ServiceHealthChanged or OperationType.ServiceChanged or OperationType.HealthCheckCompleted
            or OperationType.IncidentCreated or OperationType.IncidentStatusChanged or OperationType.IncidentResolved
            => Audience.Dashboard,
        OperationType.IncidentAssigned or OperationType.AlertCreated or OperationType.AlertOccurrenceUpdated
            or OperationType.AnomalyDetected or OperationType.RootCauseCompleted or OperationType.ErrorActivity
            => Audience.Operations,
        OperationType.SimulatorModeChanged => Audience.LocalAdmin,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}

// Receive only. There are no client-callable broadcast or subscription methods.
[Authorize(Policy = Policies.Read)]
public sealed class OperationsHub(Subscribers subscribers, IAuthorizationService authorization,
    IWebHostEnvironment environment, IConfiguration config) : Hub<IOperationsClient>
{
    public const string Route = "/api/hubs/operations";

    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        if (!Guid.TryParse(user.FindFirstValue("sid"), out var sid) ||
            !long.TryParse(user.FindFirstValue("exp"), out var expires) ||
            user.FindFirstValue("sub") is not { } id)
        {
            Context.Abort();
            return;
        }
        var access = (await authorization.AuthorizeAsync(user, Policies.Operate)).Succeeded
            ? Audience.Operations : Audience.Dashboard;
        var http = Context.GetHttpContext();
        if (environment.IsDevelopment() && config.GetValue<bool>("Demo:SimulatorEnabled") &&
            http?.Connection.RemoteIpAddress is { } peer && IPAddress.IsLoopback(peer) &&
            !http.Request.Headers.ContainsKey("Forwarded") && !http.Request.Headers.ContainsKey("X-Forwarded-For") &&
            (await authorization.AuthorizeAsync(user, Policies.Admin)).Succeeded)
            access = Audience.LocalAdmin;

        subscribers.Active[Context.ConnectionId] = new(Context.ConnectionId, sid, id,
            DateTimeOffset.FromUnixTimeSeconds(expires), access, Context.Abort);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        subscribers.Active.TryRemove(Context.ConnectionId, out _);
        return base.OnDisconnectedAsync(exception);
    }
}
