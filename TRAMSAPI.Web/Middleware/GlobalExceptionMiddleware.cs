using System.Text.Json;
using TRAMSAPI.Application.Common.Exceptions;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Services;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Web.Middleware;

/// <summary>
/// Catches unhandled exceptions, logs full details into tb_trams_error_log, and writes a uniform ApiResponse.
/// </summary>
public class GlobalExceptionMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(
        RequestDelegate next,
        IServiceScopeFactory scopeFactory,
        ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception ex)
    {
        var traceId = context.TraceIdentifier;

        var (statusCode, errors) = ex switch
        {
            AppException appEx => (appEx.StatusCode, appEx.Errors),
            ArgumentException => (StatusCodes.Status400BadRequest, null),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, null),
            UnauthorizedAccessException => (StatusCodes.Status403Forbidden, null),
            KeyNotFoundException => (StatusCodes.Status404NotFound, null),
            OperationCanceledException => (StatusCodes.Status408RequestTimeout, null),
            TimeoutException => (StatusCodes.Status408RequestTimeout, null),
            _ when BaseService.IsTransientDatabaseFailure(ex) => (StatusCodes.Status503ServiceUnavailable, null),
            InvalidOperationException => (StatusCodes.Status409Conflict, null),
            _ => (StatusCodes.Status500InternalServerError, null)
        };

        if (statusCode >= 500)
        {
            _logger.LogError(ex, ">>> [UNHANDLED EXCEPTION] TraceId: {TraceId} | Error: {Message}", traceId, ex.Message);
        }
        else
        {
            _logger.LogWarning(">>> [REQUEST EXCEPTION] TraceId: {TraceId} | Status {StatusCode} | Error: {Message}", traceId, statusCode, ex.Message);
        }

        await TryPersistErrorLogAsync(context, ex, statusCode);

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = statusCode;

        var message = statusCode switch
        {
            StatusCodes.Status503ServiceUnavailable when ex is AppException => ex.Message,
            StatusCodes.Status502BadGateway when ex is AppException => ex.Message,
            StatusCodes.Status503ServiceUnavailable => "The database service is temporarily unavailable. Please try again shortly.",
            >= 500 => "An unexpected server error occurred while processing your request. Please try again or contact support.",
            StatusCodes.Status408RequestTimeout => "The request timed out before completion. Please try again.",
            StatusCodes.Status400BadRequest when ex is BadHttpRequestException => "The submitted request format is invalid. Please check your payload and try again.",
            _ => ex.Message
        };

        var response = ApiResponse.Fail(message, statusCode, errors, traceId);
        await context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions));
    }

    private async Task TryPersistErrorLogAsync(HttpContext context, Exception ex, int statusCode)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            long? tenantId = long.TryParse(context.User?.FindFirst("tenant_id")?.Value, out var tid) ? tid : null;
            long? userId = long.TryParse(context.User?.FindFirst("user_id")?.Value, out var uid) ? uid : null;

            HttpMethodType? method = Enum.TryParse<HttpMethodType>(context.Request.Method, true, out var parsed)
                ? parsed
                : null;

            var path = context.Request.Path.Value;
            if (path is { Length: > 500 }) path = path[..500];

            var exType = ex.GetType().FullName ?? ex.GetType().Name;
            if (exType.Length > 255) exType = exType[..255];

            var log = new ErrorLog
            {
                TenantId = tenantId,
                UserId = userId,
                RequestPath = path,
                HttpMethod = method,
                StatusCode = statusCode,
                ErrorMessage = ex.InnerException != null ? $"{ex.Message} | Inner: {ex.InnerException.Message}" : ex.Message,
                ExceptionType = exType,
                StackTrace = ex.StackTrace,
                Source = "API",
                CreatedAt = DateTime.UtcNow
            };

            await db.ErrorLogs.AddAsync(log);
            await db.SaveChangesAsync();
        }
        catch (Exception logEx)
        {
            _logger.LogWarning(logEx, "Could not persist exception to tb_trams_error_log.");
        }
    }
}
