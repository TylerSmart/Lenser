using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Ingestion;
using App.Core.LiveTail;
using App.Core.Observability;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class PhysicalHostGroupingTests
{
    private sealed class RecordingBroadcaster : ITelemetryStreamBroadcaster
    {
        public List<IReadOnlyList<LiveTelemetryEventDto>> Batches { get; } = [];

        public Task PublishBatchAsync(
            IReadOnlyList<LiveTelemetryEventDto> events,
            CancellationToken cancellationToken = default
        )
        {
            Batches.Add(events);
            return Task.CompletedTask;
        }

        public Task PublishDashboardRefreshSignalAsync(
            LiveDashboardRefreshSignalDto signal,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }

    private AppDbContext _db = null!;
    private MemoryCache _cache = null!;
    private ApplicationService _appService = null!;
    private HostService _hostService = null!;
    private AlarmService _alarmService = null!;
    private IngestionService _ingestionService = null!;
    private RecordingBroadcaster _broadcaster = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"PhysicalHost_Unit_{Guid.NewGuid():N}")
            .Options;
        _db = new AppDbContext(options);
        _cache = new MemoryCache(new MemoryCacheOptions());
        _broadcaster = new RecordingBroadcaster();
        _appService = new ApplicationService(_db);
        _hostService = new HostService(_db);
        _alarmService = new AlarmService(_db);
        var sourceMapService = new SourceMapService(_db, new ConfigurationBuilder().Build());
        _ingestionService = new IngestionService(_db, _cache, sourceMapService, _broadcaster);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _cache.Dispose();
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    [TestMethod]
    public async Task AssignPhysicalHostAsync_ValidatesGroupsResolvesLegacyIncidentsAndUngroups()
    {
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _hostService.AssignPhysicalHostAsync(new AssignPhysicalHostRequest([], "truenas-scale"))
        );

        var app1 = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Coach", ApplicationEnvironment.Production)
        );
        var app2 = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Slide", ApplicationEnvironment.Production)
        );

        await _alarmService.EnsureDefaultAlarmPackSeededAsync();
        var satRule = await _db.AlarmRules.FirstAsync(r =>
            r.RuleType == AlarmRuleType.ResourceSaturation
        );

        var now = DateTimeOffset.UtcNow;
        var host1 = new HostNode
        {
            Id = Guid.NewGuid(),
            ApplicationId = app1.Id,
            HostName = "coach-container",
            InstanceId = "coach:dotnet-api",
            Role = HostRole.DotNetApi,
            LastHeartbeatAt = now,
            IsOnline = true,
        };
        var host2 = new HostNode
        {
            Id = Guid.NewGuid(),
            ApplicationId = app2.Id,
            HostName = "slide-container",
            InstanceId = "slide:dotnet-api",
            Role = HostRole.DotNetApi,
            LastHeartbeatAt = now,
            IsOnline = true,
        };
        _db.HostNodes.AddRange(host1, host2);
        _db.MetricSamples.AddRange(
            new MetricSample
            {
                ApplicationId = app1.Id,
                HostNodeId = host1.Id,
                Timestamp = now,
                CpuPercent = 12,
                ProcessCpuPercent = 1.5,
                RamPercent = 87,
                GcHeapMb = 44.2,
            },
            new MetricSample
            {
                ApplicationId = app2.Id,
                HostNodeId = host2.Id,
                Timestamp = now,
                CpuPercent = 14,
                ProcessCpuPercent = 2.1,
                RamPercent = 87,
                GcHeapMb = 38.4,
            }
        );

        _db.AlarmIncidents.AddRange(
            new AlarmIncident
            {
                Id = Guid.NewGuid(),
                AlarmRuleId = satRule.Id,
                ApplicationId = app1.Id,
                HostNodeId = host1.Id,
                DeduplicationKey = $"sat:{host1.Id}",
                Status = AlarmIncidentStatus.Triggered,
                Severity = AlarmSeverity.Critical,
                Title = "Legacy sat 1",
                Summary = "Legacy 1",
                TriggeredAt = now.AddMinutes(-5),
            },
            new AlarmIncident
            {
                Id = Guid.NewGuid(),
                AlarmRuleId = satRule.Id,
                ApplicationId = app2.Id,
                HostNodeId = host2.Id,
                DeduplicationKey = $"sat:{host2.Id}",
                Status = AlarmIncidentStatus.Triggered,
                Severity = AlarmSeverity.Critical,
                Title = "Legacy sat 2",
                Summary = "Legacy 2",
                TriggeredAt = now.AddMinutes(-5),
            }
        );
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _hostService.AssignPhysicalHostAsync(new AssignPhysicalHostRequest([host1.Id], "a"))
        );

        var assigned = await _hostService.AssignPhysicalHostAsync(
            new AssignPhysicalHostRequest([host1.Id, host2.Id], "  truenas-scale  ")
        );
        Assert.AreEqual(2, assigned.UpdatedCount);
        Assert.AreEqual("truenas-scale", assigned.PhysicalHostName);

        var detail = await _hostService.GetHostDetailAsync(host1.Id);
        Assert.IsNotNull(detail);
        Assert.AreEqual("truenas-scale", detail.Summary.PhysicalHostName);
        Assert.IsNotNull(detail.SiblingInstances);
        Assert.HasCount(2, detail.SiblingInstances);

        var legacyOpenCount = await _db.AlarmIncidents.CountAsync(i =>
            i.Status != AlarmIncidentStatus.Resolved
        );
        Assert.AreEqual(0, legacyOpenCount);

        var ungrouped = await _hostService.AssignPhysicalHostAsync(
            new AssignPhysicalHostRequest([host1.Id], null)
        );
        Assert.IsNull(ungrouped.PhysicalHostName);

        var afterUngroup = await _hostService.GetHostDetailAsync(host1.Id);
        Assert.IsNotNull(afterUngroup);
        Assert.IsNull(afterUngroup.Summary.PhysicalHostName);
        Assert.IsNotNull(afterUngroup.SiblingInstances);
        Assert.HasCount(1, afterUngroup.SiblingInstances);
    }

    [TestMethod]
    public async Task IngestionService_PreservesPhysicalHostNameAcrossContainerRestartsAndPromotesYamlOverride()
    {
        var app = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("WhereHouse", ApplicationEnvironment.Production)
        );
        var key = await _appService.CreateIngestionKeyAsync(
            app.Id,
            new CreateIngestionKeyRequest("Key")
        );

        await _ingestionService.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            "127.0.0.1",
            new IngestBatchRequest(
                Host: new IngestHostDescriptor("3f8a91c2b4e0", "dotnet-api", HostRole.DotNetApi),
                Metrics:
                [
                    new IngestMetricSampleItem(
                        DateTimeOffset.UtcNow,
                        15.0,
                        2.5,
                        4000,
                        64000,
                        62.5,
                        GcHeapMb: 51.4
                    ),
                ]
            )
        );

        var node = await _db.HostNodes.SingleAsync();
        await _hostService.AssignPhysicalHostAsync(
            new AssignPhysicalHostRequest([node.Id], "truenas-scale")
        );

        // Next container recreate sends different ephemeral 12-hex ID -> maps to same node and preserves PhysicalHostName
        await _ingestionService.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            "127.0.0.1",
            new IngestBatchRequest(
                Host: new IngestHostDescriptor("9c02d71a88bb", "dotnet-api", HostRole.DotNetApi),
                Metrics:
                [
                    new IngestMetricSampleItem(
                        DateTimeOffset.UtcNow,
                        18.0,
                        3.1,
                        4100,
                        64000,
                        64.0,
                        GcHeapMb: 55.0
                    ),
                ]
            )
        );

        var reloaded = await _db.HostNodes.SingleAsync();
        Assert.AreEqual("truenas-scale", reloaded.PhysicalHostName);

        var metricEvent = _broadcaster
            .Batches.SelectMany(b => b)
            .Last(e => e.Kind == LiveTelemetryEventKind.HostMetric);
        Assert.IsNotNull(metricEvent.HostMetric);
        Assert.AreEqual("truenas-scale", metricEvent.HostMetric.Summary.PhysicalHostName);
        Assert.AreEqual(3.1, metricEvent.HostMetric.Summary.ProcessCpuPercent);
        Assert.AreEqual(55.0, metricEvent.HostMetric.Summary.GcHeapMb);

        // Switching YAML later to explicit LENSER_HOST_NAME=truenas-scale promotes the existing row cleanly
        await _ingestionService.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            "127.0.0.1",
            new IngestBatchRequest(
                Host: new IngestHostDescriptor("truenas-scale", "dotnet-api", HostRole.DotNetApi),
                Metrics:
                [
                    new IngestMetricSampleItem(
                        DateTimeOffset.UtcNow,
                        20.0,
                        4.0,
                        4200,
                        64000,
                        65.6,
                        GcHeapMb: 58.0
                    ),
                ]
            )
        );

        Assert.AreEqual(1, await _db.HostNodes.CountAsync());
        var promoted = await _db.HostNodes.SingleAsync();
        Assert.AreEqual("truenas-scale", promoted.HostName);
    }

    [TestMethod]
    public async Task AlarmService_DeduplicatesMachineSaturationGpuThermalHeartbeatAndRespectsGroupSilences()
    {
        await _alarmService.EnsureDefaultAlarmPackSeededAsync();

        var gpuJson =
            """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":40,"vramUsedMb":8000,"vramTotalMb":24000,"vramPercent":33,"temperatureC":91,"powerDrawWatts":320}]""";
        var now = DateTimeOffset.UtcNow;

        var hostIds = new List<Guid>();
        for (var i = 1; i <= 6; i++)
        {
            var app = await _appService.CreateApplicationAsync(
                new CreateApplicationRequest($"NasApp{i}", ApplicationEnvironment.Production)
            );
            var host = new HostNode
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostName = $"nasapp{i}-container",
                PhysicalHostName = "truenas-scale",
                InstanceId = $"nasapp{i}:dotnet-api",
                Role = HostRole.DotNetApi,
                LastHeartbeatAt = now,
                IsOnline = true,
            };
            _db.HostNodes.Add(host);
            hostIds.Add(host.Id);

            _db.MetricSamples.Add(
                new MetricSample
                {
                    ApplicationId = app.Id,
                    HostNodeId = host.Id,
                    Timestamp = now.AddSeconds(-15),
                    CpuPercent = 22.0,
                    RamPercent = 92.5,
                    DiskUsedPercent = 12.0,
                    GpuMetricsJson = gpuJson,
                }
            );
        }

        // Also add a bounded-cgroup container with its own memory limit exceeding threshold
        var boundedNodeId = hostIds[0];
        _db.MetricSamples.Add(
            new MetricSample
            {
                ApplicationId = (await _db.HostNodes.FindAsync(boundedNodeId))!.ApplicationId,
                HostNodeId = boundedNodeId,
                Timestamp = now.AddSeconds(-5),
                CpuPercent = 25.0,
                RamPercent = 95.0,
                ContainerMemoryLimitMb = 1024,
                DiskUsedPercent = 12.0,
            }
        );
        await _db.SaveChangesAsync();

        var eval1 = await _alarmService.EvaluateRulesAsync();
        Assert.AreEqual(3, eval1.IncidentsTriggered); // 1 sat:machine + 1 sat:cgroup + 1 gputemp:machine

        var incidents = await _alarmService.SearchIncidentsAsync(new AlarmIncidentQuery());
        var satMachine = incidents
            .Items.Where(i =>
                i.RuleType == AlarmRuleType.ResourceSaturation
                && i.DeduplicationKey.StartsWith("sat:machine:", StringComparison.Ordinal)
            )
            .ToList();
        var satCgroup = incidents
            .Items.Where(i =>
                i.RuleType == AlarmRuleType.ResourceSaturation
                && i.DeduplicationKey.StartsWith("sat:cgroup:", StringComparison.Ordinal)
            )
            .ToList();
        var gpuIncidents = incidents
            .Items.Where(i => i.RuleType == AlarmRuleType.GpuThermalThreshold)
            .ToList();

        Assert.HasCount(1, satMachine);
        StringAssert.Contains(satMachine[0].Summary, "across 6 containers");
        Assert.HasCount(1, satCgroup);
        Assert.HasCount(1, gpuIncidents);

        // Recovery auto-resolves machine incidents
        _db.MetricSamples.RemoveRange(_db.MetricSamples);
        await _db.SaveChangesAsync();
        _db.MetricSamples.Add(
            new MetricSample
            {
                ApplicationId = (await _db.HostNodes.FindAsync(boundedNodeId))!.ApplicationId,
                HostNodeId = boundedNodeId,
                Timestamp = DateTimeOffset.UtcNow,
                CpuPercent = 10.0,
                RamPercent = 45.0,
                DiskUsedPercent = 12.0,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":10,"vramUsedMb":2000,"vramTotalMb":24000,"vramPercent":8,"temperatureC":50,"powerDrawWatts":90}]""",
            }
        );
        await _db.SaveChangesAsync();

        await _alarmService.EvaluateRulesAsync();
        var evalResolved = await _alarmService.EvaluateRulesAsync();
        Assert.AreEqual(3, evalResolved.IncidentsAutoResolved);

        // HeartbeatMissing: 1 offline container among 6 fires container-specific alert
        var offlineOne = await _db.HostNodes.FindAsync(hostIds[5]);
        offlineOne!.LastHeartbeatAt = now.AddMinutes(-10);
        await _db.SaveChangesAsync();

        await _alarmService.EvaluateRulesAsync();
        var partialHb = await _db
            .AlarmIncidents.AsNoTracking()
            .Where(i =>
                i.Status != AlarmIncidentStatus.Resolved
                && i.DeduplicationKey.StartsWith("hb:", StringComparison.Ordinal)
            )
            .ToListAsync();
        Assert.HasCount(1, partialHb);
        Assert.AreEqual($"hb:host:{hostIds[5]}", partialHb[0].DeduplicationKey);
        StringAssert.Contains(partialHb[0].Title, "Container heartbeat missing:");

        // When ALL 6 go offline, only 1 machine-level heartbeat missing alert fires
        foreach (var id in hostIds)
        {
            var h = await _db.HostNodes.FindAsync(id);
            h!.LastHeartbeatAt = now.AddMinutes(-10);
        }
        await _db.SaveChangesAsync();

        await _alarmService.EvaluateRulesAsync();
        var machineHb = await _db
            .AlarmIncidents.AsNoTracking()
            .Where(i =>
                i.Status != AlarmIncidentStatus.Resolved
                && i.DeduplicationKey == "hb:machine:truenas-scale"
            )
            .ToListAsync();
        Assert.HasCount(1, machineHb);
        StringAssert.Contains(machineHb[0].Title, "Host heartbeat missing: truenas-scale");

        // Recovering 1 container immediately auto-resolves hb:machine:truenas-scale
        var recoveredOne = await _db.HostNodes.FindAsync(hostIds[0]);
        recoveredOne!.LastHeartbeatAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();
        await _alarmService.EvaluateRulesAsync();

        var remainingMachineHb = await _db
            .AlarmIncidents.AsNoTracking()
            .Where(i =>
                i.Status != AlarmIncidentStatus.Resolved
                && i.DeduplicationKey == "hb:machine:truenas-scale"
            )
            .CountAsync();
        Assert.AreEqual(0, remainingMachineHb);

        // Silence window placed on hostIds[1] suppresses machine-level saturation even if hostIds[0] is primary
        await _alarmService.CreateSilenceWindowAsync(
            new CreateAlarmSilenceWindowRequest("NAS Maintenance", 60, HostNodeId: hostIds[1])
        );
        _db.MetricSamples.Add(
            new MetricSample
            {
                ApplicationId = recoveredOne.ApplicationId,
                HostNodeId = recoveredOne.Id,
                Timestamp = DateTimeOffset.UtcNow,
                CpuPercent = 96.0,
                RamPercent = 96.0,
                DiskUsedPercent = 12.0,
            }
        );
        await _db.SaveChangesAsync();

        await _alarmService.EvaluateRulesAsync();
        var silencedSat = await _db
            .AlarmIncidents.AsNoTracking()
            .Where(i =>
                i.Status != AlarmIncidentStatus.Resolved
                && i.DeduplicationKey == "sat:machine:truenas-scale"
            )
            .CountAsync();
        Assert.AreEqual(0, silencedSat);
    }
}
