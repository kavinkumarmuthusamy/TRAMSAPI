namespace TRAMSAPI.Application.DTOs.Common;

public enum ServiceErrorType
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    Unauthorized = 4,
    Forbidden = 5,
    InternalError = 6,
    RequestTimeout = 7,
    ServiceUnavailable = 8
}

/// <summary>
/// Unified service operation result wrapping HTTP status code, error classification, and <see cref="ApiResponse{T}"/>.
/// </summary>
public sealed class ServiceResult<T>
{
    public int StatusCode { get; }
    public ServiceErrorType ErrorType { get; }
    public ApiResponse<T> Response { get; }

    public bool Success => Response.Success;
    public string Message => Response.Message;
    public T? Data => Response.Data;
    public IReadOnlyList<string>? Errors => Response.Errors;

    private ServiceResult(int statusCode, ServiceErrorType errorType, ApiResponse<T> response)
    {
        StatusCode = statusCode;
        ErrorType = errorType;
        Response = response;
    }

    public static ServiceResult<T> Ok(T data, string message = "Success") =>
        new(200, ServiceErrorType.None, ApiResponse<T>.Ok(data, message, 200));

    public static ServiceResult<T> Created(T data, string message = "Created successfully.") =>
        new(201, ServiceErrorType.None, ApiResponse<T>.Ok(data, message, 201));

    public static ServiceResult<T> BadRequest(string message, IReadOnlyList<string>? errors = null) =>
        new(400, ServiceErrorType.Validation, ApiResponse<T>.Fail(message, 400, errors));

    public static ServiceResult<T> Unauthorized(string message = "Unauthorized access.") =>
        new(401, ServiceErrorType.Unauthorized, ApiResponse<T>.Fail(message, 401));

    public static ServiceResult<T> Forbidden(string message = "You do not have permission to perform this action.") =>
        new(403, ServiceErrorType.Forbidden, ApiResponse<T>.Fail(message, 403));

    public static ServiceResult<T> NotFound(string message) =>
        new(404, ServiceErrorType.NotFound, ApiResponse<T>.Fail(message, 404));

    public static ServiceResult<T> RequestTimeout(string message = "The request timed out before completing. Please try again.") =>
        new(408, ServiceErrorType.RequestTimeout, ApiResponse<T>.Fail(message, 408));

    public static ServiceResult<T> Conflict(string message) =>
        new(409, ServiceErrorType.Conflict, ApiResponse<T>.Fail(message, 409));

    public static ServiceResult<T> InternalServerError(string message) =>
        new(500, ServiceErrorType.InternalError, ApiResponse<T>.Fail(message, 500));

    public static ServiceResult<T> ServiceUnavailable(string message) =>
        new(503, ServiceErrorType.ServiceUnavailable, ApiResponse<T>.Fail(message, 503));

    public static ServiceResult<T> BadGateway(string message) =>
        new(502, ServiceErrorType.ServiceUnavailable, ApiResponse<T>.Fail(message, 502));

    public static ServiceResult<T> Fail(ServiceErrorType errorType, string message, IReadOnlyList<string>? errors = null)
    {
        var statusCode = MapStatusCode(errorType);
        return new(statusCode, errorType, ApiResponse<T>.Fail(message, statusCode, errors));
    }

    private static int MapStatusCode(ServiceErrorType errorType) => errorType switch
    {
        ServiceErrorType.Unauthorized => 401,
        ServiceErrorType.Forbidden => 403,
        ServiceErrorType.NotFound => 404,
        ServiceErrorType.RequestTimeout => 408,
        ServiceErrorType.Conflict => 409,
        ServiceErrorType.InternalError => 500,
        ServiceErrorType.ServiceUnavailable => 503,
        _ => 400
    };
}
