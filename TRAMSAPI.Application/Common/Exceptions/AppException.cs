namespace TRAMSAPI.Application.Common.Exceptions;

/// <summary>
/// Base exception class for custom application and domain validation errors.
/// </summary>
public abstract class AppException : Exception
{
    public int StatusCode { get; }
    public IReadOnlyList<string> Errors { get; }

    protected AppException(string message, int statusCode = 400, IReadOnlyList<string>? errors = null)
        : base(message)
    {
        StatusCode = statusCode;
        Errors = errors is { Count: > 0 } ? errors : new[] { message };
    }
}

public class BadRequestException : AppException
{
    public BadRequestException(string message, IReadOnlyList<string>? errors = null)
        : base(message, 400, errors) { }
}

public class UnauthorizedException : AppException
{
    public UnauthorizedException(string message = "You are not authorized to perform this action.")
        : base(message, 401) { }
}

public class ForbiddenException : AppException
{
    public ForbiddenException(string message = "You do not have permission to access this resource.")
        : base(message, 403) { }
}

public class NotFoundException : AppException
{
    public NotFoundException(string message)
        : base(message, 404) { }

    public NotFoundException(string entityName, object key)
        : base($"{entityName} with ID ({key}) was not found.", 404) { }
}

public class ConflictException : AppException
{
    public ConflictException(string message)
        : base(message, 409) { }
}

public class ValidationException : AppException
{
    public ValidationException(IReadOnlyList<string> errors)
        : base("One or more validation errors occurred.", 400, errors) { }
}

public class BadGatewayException : AppException
{
    public BadGatewayException(string message = "Upstream AI engine request failed.")
        : base(message, 502) { }
}

public class ServiceUnavailableException : AppException
{
    public ServiceUnavailableException(string message = "Configured AI provider or service is unavailable.")
        : base(message, 503) { }
}
