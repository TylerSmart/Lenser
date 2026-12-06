import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import { LiveTailService } from './live-tail.service';

describe('LiveTailService', () => {
  let service: LiveTailService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        LiveTailService,
        {
          provide: AuthService,
          useValue: { token: signal<string | null>(null) },
        },
      ],
    });
    service = TestBed.inject(LiveTailService);
  });

  it('buffers incoming events while paused and flushes on resume', () => {
    service.ingestIncomingBatch([
      {
        id: '1',
        kind: 0,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T00:00:00Z',
        severity: 'info',
        title: '[Information] Startup',
        summary: 'Ready',
        traceId: null,
        issueId: null,
        hostNodeId: null,
        incidentId: null,
        logLevel: 2,
      },
    ]);
    expect(service.events().length).toBe(1);

    service.togglePause();
    expect(service.paused()).toBe(true);

    service.ingestIncomingBatch([
      {
        id: '2',
        kind: 1,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T00:00:05Z',
        severity: 'warning',
        title: 'GET /api/fail (404)',
        summary: '12 ms',
        traceId: 'trace-1',
        issueId: null,
        hostNodeId: null,
        incidentId: null,
        logLevel: null,
      },
    ]);
    expect(service.events().length).toBe(1);

    service.togglePause();
    expect(service.paused()).toBe(false);
    expect(service.events().length).toBe(2);

    service.clear();
    expect(service.events().length).toBe(0);
  });

  it('emits hostMetric$ updates even when Live Tail stream is paused', () => {
    const received: number[] = [];
    service.hostMetric$.subscribe((u) => received.push(u.point.cpuPercent));

    service.togglePause();
    service.ingestIncomingBatch([
      {
        id: 'metric-1',
        kind: 3,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T00:00:10Z',
        severity: 'info',
        title: 'Host node-1',
        summary: 'CPU 44.5%',
        traceId: null,
        issueId: null,
        hostNodeId: 'host-1',
        incidentId: null,
        logLevel: null,
        hostMetric: {
          summary: {
            id: 'host-1',
            applicationId: 'app-1',
            applicationName: 'Lenser',
            hostName: 'node-1',
            instanceId: 'inst-1',
            role: 0,
            osDescription: null,
            architecture: null,
            cpuModel: null,
            logicalCores: 8,
            totalMemoryMb: 16384,
            sdkVersion: '0.1.0',
            lastHeartbeatAt: '2026-12-05T00:00:10Z',
            isOnline: true,
            cpuPercent: 44.5,
            ramPercent: 50,
            diskUsedPercent: 30,
            gpuCount: 0,
            maxGpuUtilizationPercent: null,
            maxGpuVramPercent: null,
          },
          point: {
            timestamp: '2026-12-05T00:00:10Z',
            cpuPercent: 44.5,
            processCpuPercent: 10,
            ramUsedMb: 8192,
            ramTotalMb: 16384,
            ramPercent: 50,
            containerMemoryLimitMb: null,
            containerCpuLimitCores: null,
            gcHeapMb: 42,
            threadPoolQueueLength: 0,
            diskUsedPercent: 30,
            gpus: [],
          },
          gen0Collections: 1,
          gen1Collections: 0,
          gen2Collections: 0,
          gpus: [],
        },
      },
    ]);

    expect(received).toEqual([44.5]);
  });

  it('emits dashboardRefresh$ signals via ingestDashboardRefreshSignal', () => {
    const received: (string | null)[] = [];
    service.dashboardRefresh$.subscribe((sig) => received.push(sig.applicationId));

    service.ingestDashboardRefreshSignal({
      applicationId: 'app-42',
      timestamp: '2026-12-05T00:00:15Z',
    });

    expect(received).toEqual(['app-42']);
  });

  it('passes bucketMinutes as fourth argument when invoking GetDashboardSnapshot', async () => {
    const invokeSpy = vi.fn().mockResolvedValue(null);
    (service as unknown as { hubConnection: unknown }).hubConnection = {
      state: 'Connected',
      invoke: invokeSpy,
    };

    await service.requestDashboardSnapshot(['app-1'], 0, 1440, 5);
    expect(invokeSpy).toHaveBeenCalledWith('GetDashboardSnapshot', ['app-1'], 0, 1440, 5);
  });
});
