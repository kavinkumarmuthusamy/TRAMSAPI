using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Exceptions;
using TRAMSAPI.Application.DTOs.Common;

namespace TRAMSAPI.Application.Services;

/// <summary>
/// Shared service base providing centralized try/catch execution, exception classification, and string normalization.
/// </summary>
public abstract class BaseService
{
    protected readonly ILogger Logger;

    protected BaseService(ILogger logger)
    {
        Logger = logger;
    }

    protected async Task<ServiceResult<T>> ExecuteAsync<T>(
        Func<Task<ServiceResult<T>>> operation,
        string operationName,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await operation();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return HandleException<T>(ex, operationName, cancellationToken);
        }
    }

    protected ServiceResult<T> HandleException<T>(Exception ex, string operation, CancellationToken cancellationToken = default)
    {
        if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            ExceptionDispatchInfo.Capture(ex).Throw();
        }

        if (IsTransientDatabaseFailure(ex))
        {
            Logger.LogError(ex, "Transient database failure while {Operation}: {Message}", operation, ex.Message);
            return ServiceResult<T>.ServiceUnavailable(
                $"The database service is temporarily unavailable while {operation}. Please try again shortly.");
        }

        switch (ex)
        {
            case AppException appEx:
                Logger.LogWarning(appEx, "Application exception while {Operation}: {Message}", operation, appEx.Message);
                return appEx.StatusCode switch
                {
                    401 => ServiceResult<T>.Unauthorized(appEx.Message),
                    403 => ServiceResult<T>.Forbidden(appEx.Message),
                    404 => ServiceResult<T>.NotFound(appEx.Message),
                    409 => ServiceResult<T>.Conflict(appEx.Message),
                    503 => ServiceResult<T>.ServiceUnavailable(appEx.Message),
                    502 => ServiceResult<T>.BadGateway(appEx.Message),
                    _ => ServiceResult<T>.BadRequest(appEx.Message, appEx.Errors)
                };

            case ArgumentException argEx:
                Logger.LogWarning(argEx, "Validation exception while {Operation}: {Message}", operation, argEx.Message);
                return ServiceResult<T>.BadRequest(argEx.Message);

            case KeyNotFoundException notFoundEx:
                Logger.LogWarning(notFoundEx, "Resource not found while {Operation}: {Message}", operation, notFoundEx.Message);
                return ServiceResult<T>.NotFound(notFoundEx.Message);

            case UnauthorizedAccessException unauthEx:
                Logger.LogWarning(unauthEx, "Forbidden access while {Operation}: {Message}", operation, unauthEx.Message);
                return ServiceResult<T>.Forbidden(unauthEx.Message);

            case InvalidOperationException conflictEx:
                Logger.LogWarning(conflictEx, "Conflict/invalid operation while {Operation}: {Message}", operation, conflictEx.Message);
                return ServiceResult<T>.Conflict(conflictEx.Message);

            case TimeoutException timeoutEx:
                Logger.LogWarning(timeoutEx, "Timeout while {Operation}: {Message}", operation, timeoutEx.Message);
                return ServiceResult<T>.RequestTimeout($"The operation timed out while {operation}. Please try again.");
        }

        Logger.LogError(ex, "Unexpected error while {Operation}: {Message}", operation, ex.Message);

        if (ex.GetType().Name == "DbUpdateException")
        {
            var raw = (ex.InnerException?.Message ?? ex.Message ?? string.Empty).ToLowerInvariant();
            if (raw.Contains("23505") || raw.Contains("duplicate key") || raw.Contains("unique constraint"))
            {
                return ServiceResult<T>.Conflict(
                    $"A record with the same unique value already exists while {operation}.");
            }

            if (raw.Contains("23503") || raw.Contains("foreign key constraint"))
            {
                return ServiceResult<T>.BadRequest(
                    $"Unable to complete {operation} because a related record does not exist or is in use.");
            }

            if (raw.Contains("23502") || raw.Contains("null value in column"))
            {
                return ServiceResult<T>.BadRequest(
                    $"A required field was missing while {operation}. Please check your inputs.");
            }

            if (raw.Contains("22001") || raw.Contains("value too long"))
            {
                return ServiceResult<T>.BadRequest(
                    $"One of the submitted values is too long while {operation}.");
            }

            return ServiceResult<T>.InternalServerError(
                $"Unable to save changes while {operation}. Please verify your data and try again.");
        }

        return ServiceResult<T>.InternalServerError($"An unexpected error occurred while {operation}. Please try again.");
    }

    public static bool IsTransientDatabaseFailure(Exception ex)
    {
        if (ex is InvalidOperationException &&
            ex.Message.Contains("transient failure", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (Exception? current = ex; current != null; current = current.InnerException)
        {
            var typeName = current.GetType().Name;
            if (typeName.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ||
                current is SocketException ||
                (current is EndOfStreamException && current != ex) ||
                (current is TimeoutException && current != ex))
            {
                return true;
            }
        }

        return false;
    }

    protected static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    protected static PagedResultDto<TDto> ToPagedResult<TEntity, TDto>(
        IReadOnlyList<TEntity> allItems,
        PaginationFilterDto filter,
        Func<TEntity, TDto> mapper)
    {
        var page = filter.NormalizedPageNumber;
        var size = filter.NormalizedPageSize;
        var pagedItems = allItems
            .Skip((page - 1) * size)
            .Take(size)
            .Select(mapper)
            .ToList();

        return PagedResultDto<TDto>.Create(pagedItems, allItems.Count, page, size);
    }
}
