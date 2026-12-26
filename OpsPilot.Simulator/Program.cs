
var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

// Thread-safe simulated service state
var currentMode = "healthy";

// Health check endpoint
app.MapGet("/health", async (CancellationToken cancellationToken) =>
{
    var mode = Volatile.Read(ref currentMode);

    if (mode == "slow")
    {
        await Task.Delay(3000, cancellationToken);
    }

    if (mode == "down")
    {
        return Results.Json(new
        {
            service = "Payment API",
            status = "Unhealthy",
            message = "Database connection failed",
            timestamp = DateTime.UtcNow
        }, statusCode: 503);
    }

    if (mode == "error")
    {
        return Results.Json(new
        {
            service = "Payment API",
            status = "Error",
            message = "Internal server error",
            timestamp = DateTime.UtcNow
        }, statusCode: 500);
    }

    return Results.Ok(new
    {
        service = "Payment API",
        status = mode == "slow" ? "Degraded" : "Healthy",
        timestamp = DateTime.UtcNow
    });
});

// Retrieve current simulation mode
app.MapGet("/simulation/status", () =>
{
    return Results.Ok(new
    {
        service = "Payment API",
        mode = Volatile.Read(ref currentMode)
    });
});

// Change simulation mode
app.MapPost("/simulation/{mode}", (string mode) =>
{
    mode = mode.ToLowerInvariant();

    var allowedModes = new[]
    {
        "healthy",
        "slow",
        "down",
        "error"
    };

    if (!allowedModes.Contains(mode))
    {
        return Results.BadRequest(new
        {
            message = "Invalid simulation mode",
            allowedModes
        });
    }

    Interlocked.Exchange(ref currentMode, mode);

    return Results.Ok(new
    {
        service = "Payment API",
        mode,
        message = "Simulation mode updated",
        timestamp = DateTime.UtcNow
    });
});

app.Run();
