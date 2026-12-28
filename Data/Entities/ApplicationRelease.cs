namespace App.Data.Entities;

public sealed class ApplicationRelease
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public string AppVersion { get; set; } = string.Empty;

    public DateTimeOffset FirstSeenAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;

    public string? Notes { get; set; }
}
