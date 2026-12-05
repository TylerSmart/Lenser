using App.Core.Observability;

namespace App.Data.Entities;

public sealed class ExceptionOccurrence
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ExceptionIssueId { get; set; }

    public ExceptionIssue ExceptionIssue { get; set; } = null!;

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public string? TraceId { get; set; }

    public Guid? InboundRequestId { get; set; }

    public InboundRequestEvent? InboundRequest { get; set; }

    public TelemetrySourceRole SourceRole { get; set; }

    public string ExceptionType { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? StackTrace { get; set; }

    public string? ResolvedFramesJson { get; set; }

    public string? InnerExceptionsJson { get; set; }

    public string? BreadcrumbsJson { get; set; }

    public string? RequestPath { get; set; }

    public string? BrowserUrl { get; set; }

    public string? ClientIp { get; set; }

    public string? UserAgent { get; set; }

    public string? AppVersion { get; set; }

    public DateTimeOffset Timestamp { get; set; }
}
