import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let fixture: ComponentFixture<DashboardComponent>;
  let mockTelemetryService: {
    getOverview: ReturnType<typeof vi.fn>;
    getTimeSeries: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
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

    await TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetryService },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationId: signal<string | null>(null),
            selectedTimeRange: signal('24h'),
            loadApplications: vi.fn(),
            getWindowMinutes: () => 1440,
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
});
