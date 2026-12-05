namespace App.Data.Entities;

public sealed class SystemRetentionSettings : IAuditable
{
    public static readonly Guid SingletonId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public Guid Id { get; set; } = SingletonId;

    public int LogRetentionDays { get; set; } = 14;

    public int RequestRetentionDays { get; set; } = 30;

    public int IssueRetentionDays { get; set; } = 90;

    public DateTimeOffset? LastPurgeAt { get; set; }

    public long LastPurgeDeletedRows { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
