namespace App.Data.Entities;

public sealed class AlarmSilenceWindow : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public Guid? AlarmRuleId { get; set; }

    public AlarmRule? AlarmRule { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset EndsAt { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
