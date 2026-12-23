using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Web.Middleware;

/// <summary>
/// Validates authenticated requests against cached/database active user and tenant status.
/// </summary>
public class ActiveAccountValidationMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<ActiveAccountValidationMiddleware> _logger;

    public ActiveAccountValidationMiddleware(
        RequestDelegate next,
        ILogger<ActiveAccountValidationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ICurrentUser currentUser,
        IAuthRepository authRepository,
        IMemoryCache memoryCache)
    {
        if (currentUser.IsAuthenticated)
        {
            if (!currentUser.UserId.HasValue || currentUser.UserId.Value <= 0 ||
                !currentUser.TenantId.HasValue || currentUser.TenantId.Value <= 0)
            {
                _logger.LogWarning(">>> [TOKEN REJECTED] Authenticated token missing valid user_id or tenant_id claims.");
                await WriteUnauthorizedAsync(context, "Invalid or incomplete authentication token claims.");
                return;
            }

            var userId = currentUser.UserId.Value;
            var cacheKey = CacheKeys.ActiveUserStatus(userId);

            if (!memoryCache.TryGetValue(cacheKey, out CachedAccountStatus? accountStatus) || accountStatus == null)
            {
                var status = await authRepository.GetAccountStatusAsync(userId, context.RequestAborted);
                if (status.HasValue)
                {
                    accountStatus = new CachedAccountStatus(
                        status.Value.TenantId,
                        status.Value.IsUserActive,
                        status.Value.IsTenantActive);

                    memoryCache.Set(cacheKey, accountStatus, TimeSpan.FromSeconds(60));
                }
            }

            if (accountStatus == null ||
                !accountStatus.IsUserActive ||
                !accountStatus.IsTenantActive ||
                accountStatus.TenantId != currentUser.TenantId.Value)
            {
                _logger.LogWarning(
                    ">>> [ACCOUNT REJECTED] Access revoked for User {UserId} (Tenant {TenantId}).",
                    userId,
                    currentUser.TenantId.Value);

                await WriteUnauthorizedAsync(
                    context,
                    "Your account or organization is inactive. Please contact your administrator.");
                return;
            }
        }

        await _next(context);
    }

    private static Task WriteUnauthorizedAsync(HttpContext context, string message)
    {
        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;

        var payload = ApiResponse.Fail(message, StatusCodes.Status401Unauthorized, traceId: context.TraceIdentifier);
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
    }
}
