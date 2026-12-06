import { signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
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
});
