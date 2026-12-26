
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Exceptions;

namespace OpsPilot.API.Middleware;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;

    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException)
            when (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
                throw;

            await HandleExceptionAsync(context, exception);
        }
    }

    private async Task HandleExceptionAsync(
        HttpContext context,
        Exception exception)
    {
        var statusCode = exception switch
        {
            ConflictException => 409,
            DbUpdateConcurrencyException => 409,
            BusinessRuleException => 400,

            DbUpdateException
            {
                InnerException: SqlException
                {
                    Number: 2601 or 2627 or 547
                }
            } => 409,

            _ => 500
        };

        if (statusCode == 500)
        {
            _logger.LogError(
                "Unhandled {ExceptionType}. TraceId: {TraceId}",
                exception.GetType().Name,
                context.TraceIdentifier);
        }
        else
        {
            _logger.LogWarning(
                "Request failed with status {StatusCode}. " +
                "TraceId: {TraceId}",
                statusCode,
                context.TraceIdentifier);
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,

            Title = statusCode switch
            {
                400 => "Business validation failed",
                409 => "Resource conflict",
                _ => "Internal server error"
            },

            Detail = exception switch
            {
                ConflictException => exception.Message,
                DbUpdateConcurrencyException => "The record changed. Refresh and retry if still applicable.",
                BusinessRuleException => exception.Message,
                _ when statusCode == 409 =>
                    "The operation conflicts with existing records.",
                _ => "An unexpected error occurred."
            },

            Instance = context.Request.Path
        };

        problem.Extensions["traceId"] =
            context.TraceIdentifier;

        context.Response.StatusCode = statusCode;

    await context.Response.WriteAsJsonAsync(
    problem,
    options: null,
    contentType: "application/problem+json",
    cancellationToken: context.RequestAborted);
    }
}
