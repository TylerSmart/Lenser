using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Observability;
using App.Core.Retention;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class RetentionIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task RetentionStorageInspectionAndPurge_DeletesOnlyExpiredRows()
    {
        await RegisterAndAuthorizeAsync();

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Retention App", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Retention Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var oldTs = DateTimeOffset.UtcNow.AddDays(-45);
        var freshTs = DateTimeOffset.UtcNow;

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            oldTs,
                            "GET",
                            "/old",
                            "/old",
                            null,
                            200,
                            5
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            freshTs,
                            "GET",
                            "/fresh",
                            "/fresh",
                            null,
                            200,
                            5
                        ),
                    ],
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "Test",
                            "expired-log",
                            Timestamp: oldTs
                        ),
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "Test",
                            "fresh-log",
                            Timestamp: freshTs
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var before = await _client.GetFromJsonAsync<StorageInspectionDto>("/api/retention");
        Assert.IsNotNull(before);
        Assert.AreEqual(2, before.TotalExpiredRows);

        var purgeResp = await _client.PostAsync("/api/retention/purge", null);
        Assert.AreEqual(HttpStatusCode.OK, purgeResp.StatusCode);
        var purgeResult = await purgeResp.Content.ReadFromJsonAsync<RetentionPurgeResultDto>();
        Assert.IsNotNull(purgeResult);
        Assert.AreEqual(1, purgeResult.DeletedLogs);
        Assert.AreEqual(1, purgeResult.DeletedRequests);
        Assert.AreEqual(2, purgeResult.TotalDeleted);

        var after = await _client.GetFromJsonAsync<StorageInspectionDto>("/api/retention");
        Assert.IsNotNull(after);
        Assert.AreEqual(0, after.TotalExpiredRows);
    }

    [TestMethod]
    public async Task SqlServerRelationalPurge_DeletesMultiBatchAcrossAllTablesWithoutOrderByTimeout()
    {
        var baseConnectionString = ResolveDevSqlServerConnectionString();
        if (string.IsNullOrWhiteSpace(baseConnectionString))
        {
            Assert.Inconclusive("Development SQL Server connection string is not configured.");
            return;
        }

        var masterBuilder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = "master",
            ConnectTimeout = 3,
        };

        try
        {
            await using var probeConn = new SqlConnection(masterBuilder.ConnectionString);
            await probeConn.OpenAsync();
        }
        catch (Exception ex)
        {
            Assert.Inconclusive($"Local Docker SQL Server is unavailable: {ex.Message}");
            return;
        }

        var tempDbName = $"Lenser_PurgeTest_{Guid.NewGuid():N}";
        var testDbBuilder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = tempDbName,
        };

        try
        {
            await using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
            {
                await masterConn.OpenAsync();
                await using var createCmd = masterConn.CreateCommand();
                createCmd.CommandText = $"CREATE DATABASE [{tempDbName}];";
                await createCmd.ExecuteNonQueryAsync();
            }

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(testDbBuilder.ConnectionString, sql => sql.EnableRetryOnFailure())
                .Options;

            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();

            var app = new Application
            {
                Id = Guid.NewGuid(),
                Name = "SqlPurgeApp",
                Slug = "sql-purge-app",
                Environment = ApplicationEnvironment.Production,
            };
            db.Applications.Add(app);

            var rule = new AlarmRule
            {
                Id = Guid.NewGuid(),
                Name = "SqlPurgeRule",
                RuleType = AlarmRuleType.Http5xxSpike,
                Severity = AlarmSeverity.Warning,
                ThresholdValue = 5,
                WindowMinutes = 5,
                CooldownMinutes = 15,
                ApplicationId = app.Id,
                IsEnabled = true,
            };
            db.AlarmRules.Add(rule);

            var channel = new NotificationChannel
            {
                Id = Guid.NewGuid(),
                Name = "SqlPurgeChannel",
                ChannelType = NotificationChannelType.Ntfy,
                EndpointUrl = "mock://sql-purge",
                MinSeverity = AlarmSeverity.Info,
                IsEnabled = true,
                CreatedBy = "test",
                ModifiedBy = "test",
            };
            db.NotificationChannels.Add(channel);

            var monitor = new SyntheticMonitor
            {
                Id = Guid.NewGuid(),
                Name = "SqlPurgeMonitor",
                MonitorType = SyntheticMonitorType.Http,
                TargetUrlOrHost = "https://example.invalid/health",
                IntervalSeconds = 60,
                TimeoutSeconds = 10,
                IsEnabled = true,
                ApplicationId = app.Id,
                CreatedBy = "test",
                ModifiedBy = "test",
            };
            db.SyntheticMonitors.Add(monitor);

            var now = DateTimeOffset.UtcNow;
            var oldLogTs = now.AddDays(-20);
            var oldReqTs = now.AddDays(-45);
            var oldIssueTs = now.AddDays(-100);

            // > 4,000 expired LogEntries to exercise multi-batch DELETE TOP (4000)
            var logs = new List<LogEntry>(4502);
            for (var i = 0; i < 4500; i++)
            {
                logs.Add(
                    new LogEntry
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        SourceRole = TelemetrySourceRole.DotNetApi,
                        Level = TelemetryLogLevel.Information,
                        Category = "SqlPurge",
                        Message = $"expired-{i}",
                        Timestamp = oldLogTs,
                    }
                );
            }
            for (var i = 0; i < 2; i++)
            {
                logs.Add(
                    new LogEntry
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        SourceRole = TelemetrySourceRole.DotNetApi,
                        Level = TelemetryLogLevel.Information,
                        Category = "SqlPurge",
                        Message = $"fresh-{i}",
                        Timestamp = now,
                    }
                );
            }
            db.LogEntries.AddRange(logs);

            for (var i = 0; i < 50; i++)
            {
                db.DependencySpans.Add(
                    new DependencySpan
                    {
                        Id = Guid.NewGuid(),
                        TraceId = W3cTraceHelper.NewTraceId(),
                        SpanId = W3cTraceHelper.NewSpanId(),
                        ApplicationId = app.Id,
                        SpanKind = DependencySpanKind.EfCoreSql,
                        Target = "Sql",
                        OperationName = "SELECT 1",
                        DurationMs = 1.5,
                        Success = true,
                        Timestamp = oldLogTs,
                    }
                );
            }
            for (var i = 0; i < 2; i++)
            {
                db.DependencySpans.Add(
                    new DependencySpan
                    {
                        Id = Guid.NewGuid(),
                        TraceId = W3cTraceHelper.NewTraceId(),
                        SpanId = W3cTraceHelper.NewSpanId(),
                        ApplicationId = app.Id,
                        SpanKind = DependencySpanKind.EfCoreSql,
                        Target = "Sql",
                        OperationName = "SELECT 1",
                        DurationMs = 1.5,
                        Success = true,
                        Timestamp = now,
                    }
                );
            }

            for (var i = 0; i < 50; i++)
            {
                db.MetricSamples.Add(
                    new MetricSample
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        CpuPercent = 10,
                        RamPercent = 20,
                        RamUsedMb = 512,
                        RamTotalMb = 2048,
                        Timestamp = oldLogTs,
                    }
                );
            }
            for (var i = 0; i < 20; i++)
            {
                db.MetricSamples.Add(
                    new MetricSample
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = null,
                        CpuPercent = 10,
                        RamPercent = 20,
                        RamUsedMb = 512,
                        RamTotalMb = 2048,
                        Timestamp = oldLogTs,
                    }
                );
            }
            for (var i = 0; i < 2; i++)
            {
                db.MetricSamples.Add(
                    new MetricSample
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        CpuPercent = 10,
                        RamPercent = 20,
                        RamUsedMb = 512,
                        RamTotalMb = 2048,
                        Timestamp = now,
                    }
                );
            }

            for (var i = 0; i < 10; i++)
            {
                db.MetricRollups.Add(
                    new MetricRollup
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        Granularity =
                            i % 2 == 0
                                ? MetricRollupGranularity.OneMinute
                                : MetricRollupGranularity.OneHour,
                        BucketStart = oldIssueTs.AddMinutes(-i),
                        RequestCount = 1,
                    }
                );
                db.MetricRollups.Add(
                    new MetricRollup
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = null,
                        Granularity =
                            i % 2 == 0
                                ? MetricRollupGranularity.OneMinute
                                : MetricRollupGranularity.OneHour,
                        BucketStart = oldIssueTs.AddMinutes(-100 - i),
                        RequestCount = 1,
                    }
                );
            }
            for (var i = 0; i < 2; i++)
            {
                db.MetricRollups.Add(
                    new MetricRollup
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = app.Id,
                        Granularity = MetricRollupGranularity.OneMinute,
                        BucketStart = now.AddMinutes(-i),
                        RequestCount = 1,
                    }
                );
            }

            var expiredRequestIds = new List<Guid>(50);
            for (var i = 0; i < 50; i++)
            {
                var reqId = Guid.NewGuid();
                expiredRequestIds.Add(reqId);
                db.InboundRequestEvents.Add(
                    new InboundRequestEvent
                    {
                        Id = reqId,
                        TraceId = W3cTraceHelper.NewTraceId(),
                        SpanId = W3cTraceHelper.NewSpanId(),
                        ApplicationId = app.Id,
                        Method = "GET",
                        Path = $"/old/{i}",
                        StatusCode = 200,
                        DurationMs = 5,
                        Timestamp = oldReqTs,
                    }
                );
            }
            for (var i = 0; i < 2; i++)
            {
                db.InboundRequestEvents.Add(
                    new InboundRequestEvent
                    {
                        Id = Guid.NewGuid(),
                        TraceId = W3cTraceHelper.NewTraceId(),
                        SpanId = W3cTraceHelper.NewSpanId(),
                        ApplicationId = app.Id,
                        Method = "GET",
                        Path = $"/fresh/{i}",
                        StatusCode = 200,
                        DurationMs = 5,
                        Timestamp = now,
                    }
                );
            }

            var expiredIssues = new List<ExceptionIssue>(5);
            for (var i = 0; i < 5; i++)
            {
                var issue = new ExceptionIssue
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = app.Id,
                    FingerprintHash = $"exp-fp-{i}",
                    ExceptionType = "InvalidOperationException",
                    Title = $"Expired Issue {i}",
                    SourceRole = TelemetrySourceRole.DotNetApi,
                    Status = i % 2 == 0 ? ExceptionIssueStatus.Open : ExceptionIssueStatus.Resolved,
                    FirstSeenAt = oldIssueTs,
                    LastSeenAt = oldIssueTs,
                    CreatedBy = "test",
                    ModifiedBy = "test",
                };
                expiredIssues.Add(issue);
                db.ExceptionIssues.Add(issue);
            }

            var freshIssue = new ExceptionIssue
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                FingerprintHash = "fresh-fp-0",
                ExceptionType = "InvalidOperationException",
                Title = "Fresh Issue",
                SourceRole = TelemetrySourceRole.DotNetApi,
                Status = ExceptionIssueStatus.Open,
                FirstSeenAt = now,
                LastSeenAt = now,
                CreatedBy = "test",
                ModifiedBy = "test",
            };
            db.ExceptionIssues.Add(freshIssue);

            for (var i = 0; i < 10; i++)
            {
                db.ExceptionOccurrences.Add(
                    new ExceptionOccurrence
                    {
                        Id = Guid.NewGuid(),
                        ExceptionIssueId = expiredIssues[i % expiredIssues.Count].Id,
                        ApplicationId = app.Id,
                        InboundRequestId = expiredRequestIds[i],
                        SourceRole = TelemetrySourceRole.DotNetApi,
                        ExceptionType = "InvalidOperationException",
                        Message = "Old failure",
                        Timestamp = oldReqTs,
                    }
                );
            }

            // Fresh occurrence linked to an EXPIRED InboundRequestEvent: must be detached, not deleted
            var linkedFreshOccurrence = new ExceptionOccurrence
            {
                Id = Guid.NewGuid(),
                ExceptionIssueId = freshIssue.Id,
                ApplicationId = app.Id,
                InboundRequestId = expiredRequestIds[0],
                SourceRole = TelemetrySourceRole.DotNetApi,
                ExceptionType = "InvalidOperationException",
                Message = "Fresh occurrence linked to expired request",
                Timestamp = now,
            };
            db.ExceptionOccurrences.Add(linkedFreshOccurrence);

            for (var i = 0; i < 5; i++)
            {
                db.AlarmIncidents.Add(
                    new AlarmIncident
                    {
                        Id = Guid.NewGuid(),
                        AlarmRuleId = rule.Id,
                        ApplicationId = app.Id,
                        DeduplicationKey = $"exp-inc-{i}",
                        Severity = AlarmSeverity.Warning,
                        Status =
                            i % 2 == 0
                                ? AlarmIncidentStatus.Triggered
                                : AlarmIncidentStatus.Resolved,
                        Title = $"Old Incident {i}",
                        Summary = "Expired",
                        TriggeredAt = oldIssueTs,
                        CreatedBy = "test",
                        ModifiedBy = "test",
                    }
                );
            }
            db.AlarmIncidents.Add(
                new AlarmIncident
                {
                    Id = Guid.NewGuid(),
                    AlarmRuleId = rule.Id,
                    ApplicationId = app.Id,
                    DeduplicationKey = "fresh-inc-0",
                    Severity = AlarmSeverity.Warning,
                    Status = AlarmIncidentStatus.Triggered,
                    Title = "Fresh Incident",
                    Summary = "Active",
                    TriggeredAt = now,
                    CreatedBy = "test",
                    ModifiedBy = "test",
                }
            );

            for (var i = 0; i < 5; i++)
            {
                db.NotificationDeliveryLogs.Add(
                    new NotificationDeliveryLog
                    {
                        Id = Guid.NewGuid(),
                        ChannelId = channel.Id,
                        EventType = NotificationEventType.AlarmIncidentTriggered,
                        Subject = $"Old delivery {i}",
                        MessageBody = "Old",
                        Success = true,
                        DeliveredAt = oldReqTs,
                    }
                );
            }
            db.NotificationDeliveryLogs.Add(
                new NotificationDeliveryLog
                {
                    Id = Guid.NewGuid(),
                    ChannelId = channel.Id,
                    EventType = NotificationEventType.AlarmIncidentTriggered,
                    Subject = "Fresh delivery",
                    MessageBody = "Fresh",
                    Success = true,
                    DeliveredAt = now,
                }
            );

            for (var i = 0; i < 5; i++)
            {
                db.SyntheticCheckResults.Add(
                    new SyntheticCheckResult
                    {
                        Id = Guid.NewGuid(),
                        SyntheticMonitorId = monitor.Id,
                        Status = SyntheticCheckStatus.Up,
                        StatusCode = 200,
                        LatencyMs = 10,
                        Timestamp = oldReqTs,
                    }
                );
            }
            db.SyntheticCheckResults.Add(
                new SyntheticCheckResult
                {
                    Id = Guid.NewGuid(),
                    SyntheticMonitorId = monitor.Id,
                    Status = SyntheticCheckStatus.Up,
                    StatusCode = 200,
                    LatencyMs = 10,
                    Timestamp = now,
                }
            );

            await db.SaveChangesAsync();

            var retentionService = new RetentionService(db);
            var purgeResult = await retentionService.PurgeExpiredAsync();

            Assert.IsFalse(purgeResult.HasMoreExpired);
            Assert.AreEqual(4500, purgeResult.DeletedLogs);
            Assert.AreEqual(50, purgeResult.DeletedSpans);
            Assert.AreEqual(50, purgeResult.DeletedRequests);
            Assert.AreEqual(4720, purgeResult.TotalDeleted);

            Assert.AreEqual(2, await db.LogEntries.CountAsync());
            Assert.AreEqual(2, await db.DependencySpans.CountAsync());
            Assert.AreEqual(2, await db.MetricSamples.CountAsync());
            Assert.AreEqual(2, await db.MetricRollups.CountAsync());
            Assert.AreEqual(2, await db.InboundRequestEvents.CountAsync());
            Assert.AreEqual(1, await db.ExceptionIssues.CountAsync());
            Assert.AreEqual(1, await db.ExceptionOccurrences.CountAsync());
            Assert.AreEqual(1, await db.AlarmIncidents.CountAsync());
            Assert.AreEqual(1, await db.NotificationDeliveryLogs.CountAsync());
            Assert.AreEqual(1, await db.SyntheticCheckResults.CountAsync());

            var reloadedOcc = await db
                .ExceptionOccurrences.AsNoTracking()
                .SingleAsync(o => o.Id == linkedFreshOccurrence.Id);
            Assert.IsNull(reloadedOcc.InboundRequestId);
        }
        finally
        {
            try
            {
                await using var masterConn = new SqlConnection(masterBuilder.ConnectionString);
                await masterConn.OpenAsync();
                await using var dropCmd = masterConn.CreateCommand();
                dropCmd.CommandText = $"""
                    IF DB_ID(N'{tempDbName}') IS NOT NULL
                    BEGIN
                        ALTER DATABASE [{tempDbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{tempDbName}];
                    END
                    """;
                await dropCmd.ExecuteNonQueryAsync();
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private static string? ResolveDevSqlServerConnectionString()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var devSettings = Path.Combine(dir.FullName, "API", "appsettings.Development.json");
            if (File.Exists(devSettings))
            {
                var config = new ConfigurationBuilder()
                    .AddJsonFile(devSettings, optional: false)
                    .Build();
                return DataServiceCollectionExtensions.ResolveConfiguredConnectionString(config);
            }

            dir = dir.Parent;
        }

        return null;
    }

    private async Task RegisterAndAuthorizeAsync()
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var resp = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest($"u_{id}@example.com", $"user_{id}", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, resp.StatusCode);
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
    }
}
