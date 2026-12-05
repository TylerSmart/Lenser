using App.Core.Observability;

namespace App.Data.Entities;

public sealed class ExceptionIssue : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public string FingerprintHash { get; set; } = string.Empty;

    public string ExceptionType { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Culprit { get; set; }

    public TelemetrySourceRole SourceRole { get; set; }

    public ExceptionIssueStatus Status { get; set; } = ExceptionIssueStatus.Open;

    public bool IsRegressed { get; set; }

    public int RegressionCount { get; set; }

    public long OccurrenceCount { get; set; }

    public string? ResolvedInVersion { get; set; }

    public string? FirstSeenVersion { get; set; }

    public string? LastSeenVersion { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public ICollection<ExceptionOccurrence> Occurrences { get; set; } =
        new List<ExceptionOccurrence>();
}
