using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();

    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes =>
        Set<McpOAuthAuthorizationCode>();

    public DbSet<McpOAuthToken> McpOAuthTokens => Set<McpOAuthToken>();

    public DbSet<Application> Applications => Set<Application>();

    public DbSet<IngestionKey> IngestionKeys => Set<IngestionKey>();

    public DbSet<HostNode> HostNodes => Set<HostNode>();

    public DbSet<InboundRequestEvent> InboundRequestEvents => Set<InboundRequestEvent>();

    public DbSet<DependencySpan> DependencySpans => Set<DependencySpan>();

    public DbSet<LogEntry> LogEntries => Set<LogEntry>();

    public DbSet<ExceptionIssue> ExceptionIssues => Set<ExceptionIssue>();

    public DbSet<ExceptionOccurrence> ExceptionOccurrences => Set<ExceptionOccurrence>();

    public DbSet<SourceMapArtifact> SourceMapArtifacts => Set<SourceMapArtifact>();

    public DbSet<MetricSample> MetricSamples => Set<MetricSample>();

    public DbSet<MetricRollup> MetricRollups => Set<MetricRollup>();

    public DbSet<AlarmRule> AlarmRules => Set<AlarmRule>();

    public DbSet<AlarmIncident> AlarmIncidents => Set<AlarmIncident>();

    public DbSet<AlarmSilenceWindow> AlarmSilenceWindows => Set<AlarmSilenceWindow>();

    public DbSet<SyntheticMonitor> SyntheticMonitors => Set<SyntheticMonitor>();

    public DbSet<SyntheticCheckResult> SyntheticCheckResults => Set<SyntheticCheckResult>();

    public DbSet<ApplicationRelease> ApplicationReleases => Set<ApplicationRelease>();

    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();

    public DbSet<NotificationDeliveryLog> NotificationDeliveryLogs =>
        Set<NotificationDeliveryLog>();

    public DbSet<SystemRetentionSettings> SystemRetentionSettings => Set<SystemRetentionSettings>();

    public DbSet<UserInvite> UserInvites => Set<UserInvite>();

    public DbSet<PushVapidConfiguration> PushVapidConfigurations => Set<PushVapidConfiguration>();

    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public DbSet<UserNotificationPreference> UserNotificationPreferences =>
        Set<UserNotificationPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
