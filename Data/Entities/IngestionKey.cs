using App.Core.Observability;

namespace App.Data.Entities;

public sealed class IngestionKey : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public IngestionKeyType KeyType { get; set; } = IngestionKeyType.BackendOrRelay;

    public string KeyPrefix { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;

    public string? AllowedOrigins { get; set; }

    public int RateLimitRps { get; set; } = 200;

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
