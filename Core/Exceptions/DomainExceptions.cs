namespace App.Core.Exceptions;

public class ForbiddenException(
    string message = "You do not have permission to perform this action."
) : Exception(message);

public class ConflictException(string message, string title = "Conflict") : Exception(message)
{
    public string Title { get; } = title;
}

public class DomainValidationException(string message, string title = "Validation failed")
    : Exception(message)
{
    public string Title { get; } = title;
}

public class NotFoundException(string message = "The requested resource was not found.")
    : Exception(message);

public class UnauthorizedIngestionException(
    string message = "Invalid or revoked Lenser ingestion key."
) : Exception(message);

public class RateLimitExceededException(
    string message = "Ingestion rate limit exceeded for this key."
) : Exception(message);
