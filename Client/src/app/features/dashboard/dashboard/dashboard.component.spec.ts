import { HttpErrorResponse } from '@angular/common/http';
import { signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import {
  DashboardLiveSnapshotDto,
  LiveDashboardRefreshSignalDto,
} from '../../../core/models/observability.models';
import {
  LiveTailConnectionState,
  LiveTailService,
} from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let fixture: ComponentFixture<DashboardComponent>;
  let mockTelemetryService: {
    getOverview: ReturnType<typeof vi.fn>;
    getTimeSeries: ReturnType<typeof vi.fn>;
    getReleases: ReturnType<typeof vi.fn>;
    getEndpointLeaderboard: ReturnType<typeof vi.fn>;
  };
  let mockLiveTailService: {
    connectionState: WritableSignal<LiveTailConnectionState>;
    dashboardRefresh$: Subject<LiveDashboardRefreshSignalDto>;
    reconnected$: Subject<void>;
    connect: ReturnType<typeof vi.fn>;
    requestDashboardSnapshot: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    localStorage.clear();
    mockTelemetryService = {
      getReleases: vi.fn().mockReturnValue(of([])),
      getEndpointLeaderboard: vi.fn().mockReturnValue(
        of({
          items: [],
          totalCount: 0,
          pageNumber: 1,
          pageSize: 5,
          totalPages: 0,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
      getTimeSeries: vi
        .fn()
        .mockReturnValue(of({ granularity: 0, windowMinutes: 1440, points: [] })),
      getOverview: vi.fn().mockReturnValue(
        of({
          totalApplications: 1,
          healthyApplications: 1,
          onlineHostNodes: 1,
          totalRequests: 42,
          clientErrorRequests: 1,
          serverErrorRequests: 0,
          errorRatePercent: 0,
          avgLatencyMs: 5.5,
          p95LatencyMs: 12.1,
          threatTaggedRequests: 0,
          warningAndErrorLogs: 0,
          applications: [
            {
              id: 'app-1',
              name: 'Lenser',
              slug: 'lenser',
              environment: 0,
              description: null,
              isSystemSelfMonitor: true,
              logRetentionDays: null,
              requestRetentionDays: null,
              issueRetentionDays: null,
              lastSeenAt: null,
              healthStatus: 0,
              activeKeyCount: 0,
              requestCount24h: 42,
              errorCount24h: 0,
              avgLatencyMs24h: 5.5,
              p95LatencyMs24h: 12.1,
              createdAt: '2026-12-05T00:00:00Z',
              modifiedAt: '2026-12-05T00:00:00Z',
            },
          ],
          recentRequests: [],
          recentLogs: [],
        }),
      ),
    };

    mockLiveTailService = {
      connectionState: signal<LiveTailConnectionState>('Connected'),
      dashboardRefresh$: new Subject<LiveDashboardRefreshSignalDto>(),
      reconnected$: new Subject<void>(),
      connect: vi.fn().mockResolvedValue(undefined),
      requestDashboardSnapshot: vi.fn().mockResolvedValue(null),
    };

    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetryService },
        { provide: LiveTailService, useValue: mockLiveTailService },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
            selectedEnvironment: signal<number | null>(null),
            selectedTimeRange: signal('24h'),
            selectedGranularity: signal('auto'),
            customFrom: signal('2026-12-04T00:00'),
            customTo: signal('2026-12-05T00:00'),
            loadApplications: vi.fn(),
            getWindowMinutes: () => 1440,
            getBucketMinutes: () => null,
            getEffectiveBucketMinutes: () => 60,
            formatBucketMinutes: (m: number) => (m >= 60 ? `${Math.round(m / 60)}h` : `${m}m`),
            getTimeWindow: () => ({
              from: '2026-12-04T00:00:00Z',
              to: '2026-12-05T00:00:00Z',
            }),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  it('loads overview telemetry and renders monitored applications', () => {
    expect(mockTelemetryService.getOverview).toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Observability Overview');
    expect(fixture.nativeElement.textContent).toContain('Lenser');
  });

  it('renders interactive telemetry chart canvases when time-series points exist', () => {
    mockTelemetryService.getTimeSeries.mockReturnValue(
      of({
        granularity: 0,
        windowMinutes: 60,
        points: [
          {
            bucketStart: '2026-12-05T10:00:00Z',
            requestCount: 15,
            http4xxCount: 1,
            http5xxCount: 0,
            avgDurationMs: 24,
            p50DurationMs: 20,
            p95DurationMs: 45,
            p99DurationMs: 60,
            avgCpuPercent: 32,
            avgRamPercent: 54,
            avgGcHeapMb: 80,
            avgLcpMs: 900,
            avgInpMs: 35,
            avgClsScore: 0.01,
          },
        ],
      }),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    const canvases = fixture.nativeElement.querySelectorAll(
      '[data-testid="telemetry-chart-canvas"]',
    );
    expect(canvases.length).toBe(4);
  });

  it('renders actionable health callout and deep-link chips for warning apps', () => {
    mockTelemetryService.getOverview.mockReturnValue(
      of({
        totalApplications: 1,
        healthyApplications: 0,
        onlineHostNodes: 1,
        totalRequests: 10,
        clientErrorRequests: 0,
        serverErrorRequests: 0,
        errorRatePercent: 0,
        avgLatencyMs: 5.5,
        p95LatencyMs: 12.1,
        threatTaggedRequests: 0,
        warningAndErrorLogs: 1,
        applications: [
          {
            id: 'app-warn',
            name: 'Checkout',
            slug: 'checkout',
            environment: 0,
            description: null,
            isSystemSelfMonitor: false,
            logRetentionDays: null,
            requestRetentionDays: null,
            issueRetentionDays: null,
            lastSeenAt: null,
            healthStatus: 1,
            activeKeyCount: 1,
            requestCount24h: 10,
            errorCount24h: 0,
            avgLatencyMs24h: 5.5,
            p95LatencyMs24h: 12.1,
            createdAt: '2026-12-05T00:00:00Z',
            modifiedAt: '2026-12-05T00:00:00Z',
            openIssueCount: 1,
            activeIncidentCount: 0,
            errorLogCount24h: 2,
            healthSummary: '1 open issue · 2 error logs (24h)',
            healthSignals: [
              {
                code: 'open_issues',
                severity: 'warning',
                label: '1 open issue',
                detail: 'Latest: InvalidOperationException: Redis timeout',
                actionRoute: '/issues',
                actionQueryParams: { appId: 'app-warn', status: '0' },
              },
            ],
          },
        ],
        recentRequests: [],
        recentLogs: [],
      }),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Warning');
    expect(
      fixture.nativeElement.querySelector('[data-testid="app-health-callout"]'),
    ).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('InvalidOperationException: Redis timeout');
    const chip = fixture.nativeElement.querySelector('[data-testid="app-health-signal-chip"]');
    expect(chip?.textContent).toContain('1 open issue');
  });

  it('displays Live Sync pill and updates charts via WebSocket snapshot on dashboardRefresh$', async () => {
    vi.useFakeTimers();
    fixture.destroy();
    fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();

    const badge = fixture.nativeElement.querySelector('[data-testid="dashboard-live-sync-badge"]');
    expect(badge?.textContent).toContain('Live Sync');

    const snapshot: DashboardLiveSnapshotDto = {
      overview: {
        totalApplications: 1,
        healthyApplications: 1,
        onlineHostNodes: 1,
        totalRequests: 99,
        clientErrorRequests: 0,
        serverErrorRequests: 0,
        errorRatePercent: 0,
        avgLatencyMs: 8.2,
        p95LatencyMs: 18.4,
        threatTaggedRequests: 0,
        warningAndErrorLogs: 0,
        applications: [],
        recentRequests: [],
        recentLogs: [],
      },
      timeSeries: {
        granularity: 0,
        windowMinutes: 1440,
        points: [
          {
            bucketStart: '2026-12-05T11:00:00Z',
            requestCount: 99,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 8.2,
            p50DurationMs: 7.0,
            p95DurationMs: 18.4,
            p99DurationMs: 22.0,
            avgCpuPercent: 28,
            avgRamPercent: 45,
            avgGcHeapMb: 60,
            avgLcpMs: 880,
            avgInpMs: 24,
            avgClsScore: 0.01,
          },
        ],
      },
    };
    mockLiveTailService.requestDashboardSnapshot.mockResolvedValue(snapshot);

    mockLiveTailService.dashboardRefresh$.next({
      applicationId: 'app-1',
      timestamp: '2026-12-05T11:00:05Z',
    });

    await vi.advanceTimersByTimeAsync(850);
    await Promise.resolve();
    fixture.detectChanges();

    expect(mockLiveTailService.requestDashboardSnapshot).toHaveBeenCalledWith([], null, 1440, null);
    expect(fixture.nativeElement.textContent).toContain('99');
    expect(fixture.nativeElement.querySelector('[data-testid="vital-lcp"]')?.textContent).toContain(
      '880 ms',
    );
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="telemetry-chart-canvas"]').length,
    ).toBe(4);
  });

  it('persists Manual (Off) interval, shows Auto-Refresh Off badge, and pauses live SignalR refreshes', async () => {
    fixture.componentInstance.setRefreshInterval(0);
    fixture.detectChanges();

    expect(localStorage.getItem('lenser:dashboard-refresh-interval')).toBe('0');
    const badge = fixture.nativeElement.querySelector('[data-testid="dashboard-live-sync-badge"]');
    expect(badge?.textContent).toContain('Auto-Refresh Off');

    mockLiveTailService.dashboardRefresh$.next({
      applicationId: 'app-1',
      timestamp: '2026-12-05T11:01:00Z',
    });

    await new Promise((resolve) => setTimeout(resolve, 850));
    expect(mockLiveTailService.requestDashboardSnapshot).not.toHaveBeenCalled();

    fixture.componentInstance.setRefreshInterval(15);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(localStorage.getItem('lenser:dashboard-refresh-interval')).toBe('15');
    expect(mockLiveTailService.requestDashboardSnapshot).toHaveBeenCalledTimes(1);
    expect(
      fixture.nativeElement.querySelector('[data-testid="dashboard-live-sync-badge"]')?.textContent,
    ).toContain('Live Sync');
  });

  it('renders Reconnect pill when disconnected and triggers HTTP fallback polling when countdown expires', () => {
    vi.useFakeTimers();

    // Recreate component under fake timers so interval(100) uses fake clock
    mockLiveTailService.connectionState.set('Disconnected');
    fixture.destroy();
    fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();

    const badge = fixture.nativeElement.querySelector('[data-testid="dashboard-live-sync-badge"]');
    expect(badge?.textContent).toContain('Reconnect');

    const initialCalls = mockTelemetryService.getOverview.mock.calls.length;
    vi.advanceTimersByTime(15_200);
    fixture.detectChanges();

    expect(mockTelemetryService.getOverview.mock.calls.length).toBeGreaterThan(initialCalls);
  });

  it('reloads time-series with explicit bucketMinutes and displays active bucket badge when granularity changes', () => {
    const context = TestBed.inject(ObservabilityContextService) as unknown as {
      selectedGranularity: WritableSignal<string>;
      getBucketMinutes: () => number | null;
      getEffectiveBucketMinutes: () => number;
    };
    context.getBucketMinutes = () => 5;
    context.getEffectiveBucketMinutes = () => 5;
    mockTelemetryService.getTimeSeries.mockReturnValue(
      of({
        granularity: 0,
        windowMinutes: 1440,
        bucketMinutes: 5,
        points: [
          {
            bucketStart: '2026-12-05T11:00:00Z',
            requestCount: 12,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 14,
            p50DurationMs: 12,
            p95DurationMs: 25,
            p99DurationMs: 30,
            avgCpuPercent: 22,
            avgRamPercent: 40,
            avgGcHeapMb: 55,
            avgLcpMs: 900,
            avgInpMs: 20,
            avgClsScore: 0.01,
          },
        ],
      }),
    );

    context.selectedGranularity.set('5m');
    fixture.detectChanges();

    expect(mockTelemetryService.getTimeSeries).toHaveBeenCalledWith({
      applicationIds: [],
      windowMinutes: 1440,
      bucketMinutes: 5,
    });
    const badge = fixture.nativeElement.querySelector(
      '[data-testid="timeseries-granularity-badge"]',
    );
    expect(badge?.textContent).toContain('5m buckets');
  });

  it('normalizes version prefixes, compacts SHAs, aggregates multi-releases, and renders chart release legend cues', () => {
    mockTelemetryService.getTimeSeries.mockReturnValue(
      of({
        granularity: 0,
        windowMinutes: 60,
        points: [
          {
            bucketStart: '2026-12-05T10:00:00Z',
            requestCount: 10,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 12,
            p50DurationMs: 10,
            p95DurationMs: 25,
            p99DurationMs: 30,
            avgCpuPercent: 20,
            avgRamPercent: 40,
            avgGcHeapMb: 50,
            avgLcpMs: null,
            avgInpMs: null,
            avgClsScore: null,
          },
          {
            bucketStart: '2026-12-05T10:15:00Z',
            requestCount: 12,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 14,
            p50DurationMs: 11,
            p95DurationMs: 28,
            p99DurationMs: 32,
            avgCpuPercent: 22,
            avgRamPercent: 41,
            avgGcHeapMb: 52,
            avgLcpMs: null,
            avgInpMs: null,
            avgClsScore: null,
          },
          {
            bucketStart: '2026-12-05T10:30:00Z',
            requestCount: 8,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 10,
            p50DurationMs: 8,
            p95DurationMs: 20,
            p99DurationMs: 24,
            avgCpuPercent: 18,
            avgRamPercent: 39,
            avgGcHeapMb: 48,
            avgLcpMs: null,
            avgInpMs: null,
            avgClsScore: null,
          },
        ],
      }),
    );

    mockTelemetryService.getReleases.mockReturnValue(
      of([
        {
          id: 'rel-1',
          applicationId: 'app-1',
          applicationName: 'Lenser',
          appVersion: 'v1.12.2',
          firstSeenAt: '2026-12-05T10:01:00Z',
          lastSeenAt: '2026-12-05T10:05:00Z',
          notes: null,
        },
      ]),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    const singleMarkers = (
      fixture.componentInstance as unknown as {
        releaseMarkers: () => readonly { label: string; tooltipLines?: readonly string[] }[];
      }
    ).releaseMarkers();
    expect(singleMarkers).toHaveLength(1);
    expect(singleMarkers[0].label).toBe('Release v1.12.2');
    expect(singleMarkers[0].label).not.toContain('vv');
    expect(singleMarkers[0].tooltipLines?.[0]).toContain('Lenser v1.12.2');

    const legends = fixture.nativeElement.querySelectorAll('[data-testid="chart-release-legend"]');
    expect(legends.length).toBe(2);

    const canvases = fixture.nativeElement.querySelectorAll(
      '[data-testid="telemetry-chart-canvas"]',
    );
    expect(canvases.length).toBe(4);
    expect(canvases[0].getAttribute('data-marker-labels')).toBe('Release v1.12.2');
    expect(canvases[1].getAttribute('data-marker-labels')).toBe('Release v1.12.2');
    expect(canvases[2].getAttribute('data-marker-labels')).toBeNull();
    expect(canvases[3].getAttribute('data-marker-labels')).toBeNull();

    // Test bare semver, build metadata, SHA, and grouped multi-release labels
    mockTelemetryService.getReleases.mockReturnValue(
      of([
        {
          id: 'rel-bare',
          applicationId: 'app-1',
          applicationName: 'Lenser',
          appVersion: '1.12.2+86d0f37317d4',
          firstSeenAt: '2026-12-05T10:01:00Z',
          lastSeenAt: '2026-12-05T10:01:00Z',
          notes: 'Hotfix',
        },
        {
          id: 'rel-sha',
          applicationId: 'app-2',
          applicationName: 'Worker',
          appVersion: '86d0f37317d4',
          firstSeenAt: '2026-12-05T10:15:00Z',
          lastSeenAt: '2026-12-05T10:15:00Z',
          notes: null,
        },
        {
          id: 'rel-multi-1',
          applicationId: 'app-1',
          applicationName: 'Lenser',
          appVersion: '1.12.2',
          firstSeenAt: '2026-12-05T10:30:00Z',
          lastSeenAt: '2026-12-05T10:30:00Z',
          notes: null,
        },
        {
          id: 'rel-multi-2',
          applicationId: 'app-2',
          applicationName: 'Worker',
          appVersion: 'v2.0.0',
          firstSeenAt: '2026-12-05T10:31:00Z',
          lastSeenAt: '2026-12-05T10:31:00Z',
          notes: null,
        },
      ]),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    const multiMarkers = (
      fixture.componentInstance as unknown as {
        releaseMarkers: () => readonly { label: string; tooltipLines?: readonly string[] }[];
      }
    ).releaseMarkers();
    expect(multiMarkers.map((m) => m.label)).toEqual([
      'Release v1.12.2',
      'Release 86d0f37',
      '2 releases',
    ]);
    expect(multiMarkers[0].tooltipLines?.[0]).toContain('Lenser v1.12.2+86d0f37317d4');
    expect(multiMarkers[0].tooltipLines?.[0]).toContain('Hotfix');
    expect(multiMarkers[2].tooltipLines).toHaveLength(2);
  });

  it('displays an actionable Retry error banner instead of empty-state text when getTimeSeries fails', () => {
    mockTelemetryService.getTimeSeries.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 500,
            error: { title: 'Internal Server Error', detail: 'Rollup query failed' },
          }),
      ),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector(
      '[data-testid="timeseries-error-banner"]',
    ) as HTMLElement | null;
    expect(banner).not.toBeNull();
    expect(banner?.textContent).toContain('Rollup query failed');
    expect(banner?.textContent).toContain('Retry');
    expect(fixture.nativeElement.textContent).not.toContain(
      'No metric rollup buckets recorded yet in the selected window.',
    );

    mockTelemetryService.getTimeSeries.mockReturnValueOnce(
      of({
        granularity: 0,
        windowMinutes: 60,
        points: [
          {
            bucketStart: '2026-12-05T10:00:00Z',
            requestCount: 5,
            http4xxCount: 0,
            http5xxCount: 0,
            avgDurationMs: 12,
            p50DurationMs: 10,
            p95DurationMs: 25,
            p99DurationMs: 30,
            avgCpuPercent: 20,
            avgRamPercent: 40,
            avgGcHeapMb: 50,
            avgLcpMs: null,
            avgInpMs: null,
            avgClsScore: null,
          },
        ],
      }),
    );

    const retryBtn = banner?.querySelector('button') as HTMLButtonElement | null;
    retryBtn?.click();
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('[data-testid="timeseries-error-banner"]'),
    ).toBeNull();
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="telemetry-chart-canvas"]').length,
    ).toBe(4);
  });

  it('forwards environment and custom from/to parameters to getTimeSeries when active', () => {
    const context = TestBed.inject(ObservabilityContextService) as unknown as {
      selectedEnvironment: WritableSignal<number | null>;
      selectedTimeRange: WritableSignal<string>;
      customFrom: WritableSignal<string>;
      customTo: WritableSignal<string>;
    };

    context.selectedEnvironment.set(1);
    context.selectedTimeRange.set('custom');
    context.customFrom.set('2026-12-01T08:00');
    context.customTo.set('2026-12-01T12:00');
    fixture.detectChanges();

    expect(mockTelemetryService.getTimeSeries).toHaveBeenLastCalledWith({
      applicationIds: [],
      windowMinutes: 1440,
      bucketMinutes: null,
      environment: 1,
      from: '2026-12-04T00:00:00Z',
      to: '2026-12-05T00:00:00Z',
    });
  });

  it('formats large request, threat, log, and endpoint counts with commas', () => {
    mockTelemetryService.getOverview.mockReturnValue(
      of({
        totalApplications: 1,
        healthyApplications: 1,
        onlineHostNodes: 1,
        totalRequests: 66046,
        clientErrorRequests: 12,
        serverErrorRequests: 25,
        errorRatePercent: 0.04,
        avgLatencyMs: 7.7,
        p95LatencyMs: 90315.3,
        threatTaggedRequests: 1234,
        warningAndErrorLogs: 5678,
        applications: [
          {
            id: 'app-1',
            name: 'Lenser',
            slug: 'lenser',
            environment: 0,
            description: null,
            isSystemSelfMonitor: true,
            logRetentionDays: null,
            requestRetentionDays: null,
            issueRetentionDays: null,
            lastSeenAt: null,
            healthStatus: 0,
            activeKeyCount: 0,
            requestCount24h: 66046,
            errorCount24h: 1234,
            avgLatencyMs24h: 7.7,
            p95LatencyMs24h: 90315.3,
            createdAt: '2026-12-05T00:00:00Z',
            modifiedAt: '2026-12-05T00:00:00Z',
            openIssueCount: 1050,
            errorLogCount24h: 2345,
          },
        ],
        recentRequests: [],
        recentLogs: [],
      }),
    );
    mockTelemetryService.getEndpointLeaderboard.mockReturnValue(
      of({
        items: [
          {
            applicationId: 'app-1',
            applicationName: 'Lenser',
            method: 'GET',
            endpoint: '/api/telemetry/overview',
            requestCount: 12345,
            error4xxCount: 0,
            error5xxCount: 0,
            errorRatePercent: 0,
            avgDurationMs: 12.3,
            p50DurationMs: 10.1,
            p95DurationMs: 1500.4,
            totalDurationMs: 151843.5,
            avgSqlSpansPerReq: 2.1,
          },
        ],
        totalCount: 1,
        pageNumber: 1,
        pageSize: 5,
        totalPages: 1,
        hasPreviousPage: false,
        hasNextPage: false,
      }),
    );

    fixture.componentInstance.loadOverview();
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('66,046');
    expect(text).toContain('90,315.3 ms');
    expect(text).toContain('1,234');
    expect(text).toContain('5,678 warn/err logs');
    expect(text).toContain('1,050');
    expect(text).toContain('2,345');
    expect(text).toContain('12,345 req');
    expect(text).toContain('1,500.4 ms');
  });
});
