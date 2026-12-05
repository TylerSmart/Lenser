using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<Application> Applications => Set<Application>();

    public DbSet<IngestionKey> IngestionKeys => Set<IngestionKey>();

    public DbSet<HostNode> HostNodes => Set<HostNode>();

    public DbSet<InboundRequestEvent> InboundRequestEvents => Set<InboundRequestEvent>();

    public DbSet<DependencySpan> DependencySpans => Set<DependencySpan>();

    public DbSet<LogEntry> LogEntries => Set<LogEntry>();

    public DbSet<SystemRetentionSettings> SystemRetentionSettings => Set<SystemRetentionSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
