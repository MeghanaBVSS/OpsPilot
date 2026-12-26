using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Security;
using OpsPilot.Domain.Enums;
using static OpsPilot.Tests.Security.SecurityFixture;

namespace OpsPilot.Tests.Security;

public sealed class AuthorizationTests
{
    [Fact]
    public async Task DashboardAggregatesAndDemoBoundaries()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var viewer = await f.Operator(Roles.Viewer);
        using var admin = await f.Operator();
        var activity = await viewer.GetAsync("/api/workspace/activity?hours=24");
        activity.EnsureSuccessStatusCode();
        Assert.Equal(1, (await Json(activity)).GetProperty("points").EnumerateArray()
            .Sum(x => x.GetProperty("incidents").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/workspace/checks")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync("/api/workspace/activity?hours=700")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/simulation/down", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/simulation/down", null)).StatusCode);
    }

    [Fact]
    public async Task ViewerCanSeeSummariesButCannotRetrieveEvidenceOrPerformMutations()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var viewer = await f.Operator(Roles.Viewer);
        var incident = $"/api/incidents/{f.Incident.Id}";
        var summary = await Json(await viewer.GetAsync(incident));
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("description").ValueKind);
        foreach (var route in new[] { "/api/services", "/api/logs/statistics", "/api/dependencies/graph", "/api/incidents" })
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(route)).StatusCode);
        foreach (var route in new[] { "/api/logs", "/api/users", "/api/security/audit", $"{incident}/timeline",
            $"{incident}/logs", $"{incident}/root-cause/latest", $"/api/copilot/conversations/{Guid.NewGuid()}" })
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PatchAsJsonAsync($"{incident}/acknowledge", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/dependencies", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/services/{f.Service.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync("/api/logs", null)).StatusCode);
    }

    [Fact]
    public async Task EngineerCannotBypassCloseOrAssignmentRestrictionsAndManagerCanClose()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var engineer = await f.Operator(Roles.Engineer);
        using var manager = await f.Operator(Roles.IncidentManager);
        var route = $"/api/incidents/{f.Incident.Id}";
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync("/api/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engineer.PatchAsJsonAsync($"{route}/acknowledge", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PatchAsJsonAsync($"{route}/assign", new { assignedTeam = "test" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PatchAsJsonAsync($"{route}/assign", new { assignedTeam = "test" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync($"{route}/copilot/postmortem", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync("/api/copilot/handover", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/services", null)).StatusCode);
        await f.Db.Incidents.Where(x => x.Id == f.Incident.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, IncidentStatus.Resolved));
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PatchAsJsonAsync($"{route}/status", new { status = "Closed" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PatchAsJsonAsync($"{route}/status", new { status = "Closed" })).StatusCode);
        Assert.Equal(IncidentStatus.Closed, (await f.Db.Incidents.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task CopilotHistoryAndWritesAreBoundToTheCreator()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var owner = await f.Operator(Roles.Engineer);
        using var other = await f.Operator(Roles.IncidentManager);
        var response = await owner.PostAsJsonAsync("/api/copilot/conversations", new { incidentId = f.Incident.Id });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var route = response.Headers.Location!.PathAndQuery;
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{route}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"{route}/messages",
            new { question = "What happened?" })).StatusCode);
    }

    [Fact]
    public async Task RoleChangeAndDisableImmediatelyBlockExistingTokens()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var admin = await f.Operator();
        using var login = f.Client();
        const string email = "operator@example.org";
        var created = await admin.PostAsJsonAsync("/api/users", new
        {
            email, displayName = "Operator", f.Password, roles = new[] { Roles.Engineer }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var route = created.Headers.Location!;
        using var engineer = f.Client();
        var before = await f.Login(login, email);
        engineer.DefaultRequestHeaders.Authorization = new("Bearer", (await Json(before)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync("/api/logs")).StatusCode);
        var update = new { displayName = "Operator", isActive = true, roles = new[] { Roles.Viewer } };
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(route, update)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await engineer.GetAsync("/api/logs")).StatusCode);
        var after = await f.Login(login, email);
        engineer.DefaultRequestHeaders.Authorization = new("Bearer", (await Json(after)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync("/api/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(route, update with { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await engineer.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Login(login, email)).StatusCode);
        login.DefaultRequestHeaders.Add("Cookie", Cookie(after, "Refresh"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await login.PostAsync("/api/auth/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task CannotRevokeAnotherUsersSessionAndExpiredSessionsFail()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var admin = await f.Operator();
        using var other = await f.Operator(Roles.Viewer);
        var sessions = await Json(await admin.GetAsync("/api/auth/sessions"));
        var id = sessions[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/auth/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/auth/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/auth/me")).StatusCode);
        var yesterday = DateTime.UtcNow.AddDays(-1);
        await f.Db.UserSessions.ExecuteUpdateAsync(u => u.SetProperty(s => s.ExpiresAt, yesterday));
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/auth/me")).StatusCode);
    }
}
