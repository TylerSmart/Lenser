using App.Core.Observability;

namespace App.Data.Entities;

public sealed class Application : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public ApplicationEnvironment Environment { get; set; } = ApplicationEnvironment.Production;

    public string? Description { get; set; }

    public bool IsSystemSelfMonitor { get; set; }

    public int? LogRetentionDays { get; set; }

    public int? RequestRetentionDays { get; set; }

    public int? IssueRetentionDays { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    public ApplicationHealthStatus HealthStatus { get; set; } = ApplicationHealthStatus.Healthy;

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public ICollection<IngestionKey> IngestionKeys { get; set; } = new List<IngestionKey>();

    public ICollection<HostNode> HostNodes { get; set; } = new List<HostNode>();

    public ICollection<InboundRequestEvent> InboundRequests { get; set; } =
        new List<InboundRequestEvent>();

    public ICollection<DependencySpan> DependencySpans { get; set; } = new List<DependencySpan>();

    public ICollection<LogEntry> LogEntries { get; set; } = new List<LogEntry>();

    public ICollection<ExceptionIssue> ExceptionIssues { get; set; } = new List<ExceptionIssue>();

    public ICollection<SourceMapArtifact> SourceMapArtifacts { get; set; } =
        new List<SourceMapArtifact>();
}
