import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { Subject, Subscription, auditTime, catchError, forkJoin, interval, of } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  ApplicationReleaseDto,
  EndpointPerformanceDto,
  ObservabilityOverviewDto,
  TelemetryTimeSeriesDto,
  formatAppVersion,
  formatCompactAppVersion,
  formatEnvironmentLabel,
  formatHealthLabel,
  formatLogLevelLabel,
  healthSignalIcon,
} from '../../../core/models/observability.models';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import {
  TelemetryChartComponent,
  TelemetryChartDataset,
  TelemetryChartMarker,
} from '../../../shared/components/telemetry-chart/telemetry-chart.component';
import { ApplicationDialogComponent } from '../../applications/application-dialog/application-dialog.component';

export interface RefreshOption {
  readonly label: string;
  readonly value: number;
}

export const REFRESH_OPTIONS: readonly RefreshOption[] = [
  { label: '15 seconds', value: 15 },
  { label: '30 seconds', value: 30 },
  { label: '1 minute', value: 60 },
  { label: '2 minutes', value: 120 },
  { label: '5 minutes', value: 300 },
  { label: 'Manual (Off)', value: 0 },
];

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatChipsModule,
    MatDividerModule,
    MatIconModule,
    MatListModule,
    MatMenuModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
    TelemetryChartComponent,
  ],
  selector: 'app-dashboard',
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.scss',
})
export class DashboardComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly liveTailService = inject(LiveTailService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly formatEnv = formatEnvironmentLabel;
  protected readonly formatHealth = formatHealthLabel;
  protected readonly formatLevel = formatLogLevelLabel;
  protected readonly signalIcon = healthSignalIcon;

  readonly refreshOptions = REFRESH_OPTIONS;
  private readonly refreshStorageKey = `${APP_STORAGE_PREFIX}:dashboard-refresh-interval`;
  private lastActiveInterval = 15;
  private readonly liveRefreshTrigger$ = new Subject<void>();
  private httpRefreshSub: Subscription | null = null;
  private refreshSeq = 0;

  readonly refreshInterval = signal<number>(this.getInitialRefreshInterval());
  readonly remainingSeconds = signal<number>(this.refreshInterval());
  readonly isRefreshing = signal<boolean>(false);
  readonly isAutoRefreshEnabled = computed(() => this.refreshInterval() > 0);
  readonly connectionState = this.liveTailService.connectionState;
  readonly isLiveSynced = computed(() => this.connectionState() === 'Connected');

  readonly countdownProgress = computed(() => {
    const total = this.refreshInterval();
    if (total <= 0) return 0;
    const remaining = this.remainingSeconds();
    return Math.max(0, Math.min(100, (remaining / total) * 100));
  });

  readonly remainingTimeDisplay = computed(() => {
    const total = this.refreshInterval();
    if (total <= 0) return 'Manual';
    const remaining = this.remainingSeconds();
    if (remaining >= 60) {
      const minutes = Math.floor(remaining / 60);
      const seconds = Math.round(remaining % 60);
      return seconds > 0 ? `${minutes}m ${seconds}s` : `${minutes}m`;
    }
    return `${Math.round(remaining)}s`;
  });

  protected readonly overview = signal<ObservabilityOverviewDto | null>(null);
  protected readonly timeSeries = signal<TelemetryTimeSeriesDto | null>(null);
  protected readonly timeSeriesError = signal<string | null>(null);
  protected readonly releases = signal<readonly ApplicationReleaseDto[]>([]);
  protected readonly topEndpoints = signal<readonly EndpointPerformanceDto[]>([]);
  protected readonly isLoading = signal(true);

  protected readonly activeBucketLabel = computed<string>(() => {
    const minutes =
      this.timeSeries()?.bucketMinutes ?? this.contextService.getEffectiveBucketMinutes?.() ?? 60;
    if (this.contextService.formatBucketMinutes) {
      return this.contextService.formatBucketMinutes(minutes);
    }
    return minutes >= 60 ? `${Math.round(minutes / 60)}h` : `${minutes}m`;
  });

  protected readonly chartLabels = computed(() => {
    const series = this.timeSeries();
    const pts = series?.points ?? [];
    const bucketMinutes = series?.bucketMinutes ?? 1;
    const showDateOnly = bucketMinutes >= 1440;
    const showDate = (series?.windowMinutes ?? 60) > 1440;
    return pts.map((p) => {
      const dt = new Date(p.bucketStart);
      if (showDateOnly) {
        return dt.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
      }
      if (showDate) {
        return dt.toLocaleString(undefined, {
          month: 'short',
          day: 'numeric',
          hour: 'numeric',
          minute: '2-digit',
        });
      }
      return dt.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
    });
  });

  protected readonly releaseMarkers = computed<readonly TelemetryChartMarker[]>(() => {
    const pts = this.timeSeries()?.points ?? [];
    const rels = this.releases();
    if (pts.length === 0 || rels.length === 0) return [];

    const bucketMs = pts.map((p) => Date.parse(p.bucketStart));
    const minTs = bucketMs[0] ?? 0;
    const maxTs = (bucketMs[bucketMs.length - 1] ?? 0) + 3600_000;
    const showDate = (this.timeSeries()?.windowMinutes ?? 60) > 1440;
    const grouped = new Map<number, ApplicationReleaseDto[]>();

    for (const rel of rels) {
      const seenMs = Date.parse(rel.firstSeenAt);
      if (Number.isNaN(seenMs) || seenMs < minTs - 1800_000 || seenMs > maxTs) {
        continue;
      }
      const formattedVersion = formatAppVersion(rel.appVersion);
      if (!formattedVersion) {
        continue;
      }
      let bestIdx = 0;
      let bestDiff = Infinity;
      for (let i = 0; i < bucketMs.length; i++) {
        const diff = Math.abs(bucketMs[i] - seenMs);
        if (diff < bestDiff) {
          bestDiff = diff;
          bestIdx = i;
        }
      }
      const list = grouped.get(bestIdx) ?? [];
      if (
        !list.some(
          (item) =>
            item.applicationId === rel.applicationId &&
            formatAppVersion(item.appVersion) === formattedVersion,
        )
      ) {
        list.push(rel);
        grouped.set(bestIdx, list);
      }
    }

    return Array.from(grouped.entries()).map(([index, bucketReleases]) => {
      const label =
        bucketReleases.length === 1
          ? `Release ${formatCompactAppVersion(bucketReleases[0].appVersion)}`
          : `${bucketReleases.length} releases`;

      const tooltipLines = bucketReleases.map((rel) => {
        const dt = new Date(rel.firstSeenAt);
        const seenLabel = showDate
          ? dt.toLocaleString(undefined, {
              month: 'short',
              day: 'numeric',
              hour: 'numeric',
              minute: '2-digit',
            })
          : dt.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
        const versionLabel = formatAppVersion(rel.appVersion);
        const notes = rel.notes?.trim();
        return notes
          ? `Release: ${rel.applicationName} ${versionLabel} (first seen ${seenLabel}) — ${notes}`
          : `Release: ${rel.applicationName} ${versionLabel} (first seen ${seenLabel})`;
      });

      return { index, label, tooltipLines };
    });
  });

  protected readonly throughputDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.timeSeries()?.points ?? [];
    return [
      {
        label: 'Requests',
        data: pts.map((p) => p.requestCount),
        colorRole: 'primary',
        unit: ' reqs',
      },
      {
        label: '4xx',
        data: pts.map((p) => p.http4xxCount),
        colorRole: 'warning',
        unit: ' 4xx',
      },
      {
        label: '5xx',
        data: pts.map((p) => p.http5xxCount),
        colorRole: 'error',
        unit: ' 5xx',
      },
    ];
  });

  protected readonly latencyDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.timeSeries()?.points ?? [];
    return [
      {
        label: 'P95',
        data: pts.map((p) => p.p95DurationMs),
        colorRole: 'primary',
        fill: true,
        unit: ' ms',
      },
      {
        label: 'P50',
        data: pts.map((p) => p.p50DurationMs),
        colorRole: 'tertiary',
        dashed: true,
        unit: ' ms',
      },
    ];
  });

  protected readonly cpuRamDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.timeSeries()?.points ?? [];
    return [
      {
        label: 'CPU %',
        data: pts.map((p) => p.avgCpuPercent),
        colorRole: 'primary',
        fill: true,
        unit: '%',
      },
      {
        label: 'RAM %',
        data: pts.map((p) => p.avgRamPercent),
        colorRole: 'tertiary',
        dashed: true,
        unit: '%',
      },
    ];
  });

  protected readonly vitalsDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.timeSeries()?.points ?? [];
    return [
      {
        label: 'LCP',
        data: pts.map((p) => p.avgLcpMs),
        colorRole: 'primary',
        unit: ' ms',
      },
      {
        label: 'INP',
        data: pts.map((p) => p.avgInpMs),
        colorRole: 'warning',
        dashed: true,
        unit: ' ms',
      },
    ];
  });

  protected readonly webVitalsSummary = computed(() => {
    const pts = this.timeSeries()?.points ?? [];
    const lcpVals = pts.map((p) => p.avgLcpMs).filter((v): v is number => v !== null);
    const inpVals = pts.map((p) => p.avgInpMs).filter((v): v is number => v !== null);
    const clsVals = pts.map((p) => p.avgClsScore).filter((v): v is number => v !== null);
    return {
      lcp: lcpVals.length > 0 ? lcpVals.reduce((a, b) => a + b, 0) / lcpVals.length : null,
      inp: inpVals.length > 0 ? inpVals.reduce((a, b) => a + b, 0) / inpVals.length : null,
      cls: clsVals.length > 0 ? clsVals.reduce((a, b) => a + b, 0) / clsVals.length : null,
    };
  });

  constructor() {
    if (this.refreshInterval() > 0) {
      this.lastActiveInterval = this.refreshInterval();
    }

    this.destroyRef.onDestroy(() => {
      this.httpRefreshSub?.unsubscribe();
      this.httpRefreshSub = null;
    });

    this.setupPolling();
    this.setupRealtime();

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const range = this.contextService.selectedTimeRange();
      const granularity = this.contextService.selectedGranularity?.() ?? 'auto';
      const env = this.contextService.selectedEnvironment?.() ?? null;
      void range;
      void granularity;
      void env;
      void this.contextService.customFrom?.();
      void this.contextService.customTo?.();
      untracked(() => {
        this.loadOverview(appIds);
      });
    });
  }

  reconnectRealtime(): void {
    void this.liveTailService.connect();
  }

  setRefreshInterval(seconds: number): void {
    const wasOff = this.refreshInterval() <= 0;
    if (seconds > 0) {
      this.lastActiveInterval = seconds;
    } else {
      ++this.refreshSeq;
    }
    this.refreshInterval.set(seconds);
    this.remainingSeconds.set(seconds);
    try {
      if (typeof window !== 'undefined' && window.localStorage) {
        window.localStorage.setItem(this.refreshStorageKey, seconds.toString());
      }
    } catch {
      // Ignore storage errors
    }

    if (wasOff && seconds > 0) {
      if (this.isLiveSynced()) {
        void this.executeLiveSnapshotRefresh();
      } else {
        this.executeHttpRefresh(true);
      }
    }
  }

  toggleAutoRefresh(): void {
    if (this.refreshInterval() > 0) {
      this.lastActiveInterval = this.refreshInterval();
      this.setRefreshInterval(0);
    } else {
      this.setRefreshInterval(this.lastActiveInterval || 15);
    }
  }

  manualRefresh(): void {
    if (this.isRefreshing()) {
      return;
    }
    this.loadOverview();
  }

  loadOverview(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.executeHttpRefresh(false, appIds);
    if (this.refreshInterval() > 0) {
      this.remainingSeconds.set(this.refreshInterval());
    }
  }

  private setupRealtime(): void {
    this.liveRefreshTrigger$
      .pipe(auditTime(750), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (!this.isAutoRefreshEnabled()) {
          return;
        }
        void this.executeLiveSnapshotRefresh();
      });

    this.liveTailService.dashboardRefresh$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((sig) => {
        if (!this.isAutoRefreshEnabled()) {
          return;
        }
        const selectedIds = this.contextService.selectedApplicationIds();
        if (
          selectedIds.length > 0 &&
          sig.applicationId &&
          !selectedIds.includes(sig.applicationId)
        ) {
          return;
        }
        this.liveRefreshTrigger$.next();
      });

    this.liveTailService.reconnected$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      if (this.isAutoRefreshEnabled()) {
        this.liveRefreshTrigger$.next();
      }
    });

    void this.liveTailService.connect();
  }

  private setupPolling(): void {
    interval(100)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (this.isLiveSynced()) {
          // SignalR live sync handles updates; polling acts as an automatic offline fallback
          return;
        }

        const intervalVal = this.refreshInterval();
        if (intervalVal <= 0) {
          // Manual mode: do not count down or auto-refresh
          return;
        }

        if (this.isRefreshing()) {
          // Keep countdown steady while refresh request is in-flight
          return;
        }

        const remaining = this.remainingSeconds();
        if (remaining <= 0.1) {
          this.remainingSeconds.set(intervalVal);
          this.executeHttpRefresh(false);
        } else {
          this.remainingSeconds.set(remaining - 0.1);
        }
      });
  }

  private async executeLiveSnapshotRefresh(): Promise<void> {
    if (!this.isAutoRefreshEnabled() || this.contextService.selectedTimeRange() === 'custom') {
      return;
    }

    const seq = ++this.refreshSeq;
    const appIds = this.contextService.selectedApplicationIds();
    const env = this.contextService.selectedEnvironment?.() ?? null;
    const windowMinutes = this.contextService.getWindowMinutes();
    const bucketMinutes = this.contextService.getBucketMinutes?.() ?? null;

    const snapshot = await this.liveTailService.requestDashboardSnapshot(
      appIds,
      env,
      windowMinutes,
      bucketMinutes,
    );
    if (seq !== this.refreshSeq || !this.isAutoRefreshEnabled()) {
      return;
    }

    if (snapshot) {
      this.overview.set(snapshot.overview);
      this.timeSeries.set(snapshot.timeSeries);
      this.timeSeriesError.set(null);
      this.isLoading.set(false);
      return;
    }

    if (!this.isLiveSynced()) {
      this.executeHttpRefresh(true, appIds);
    }
  }

  private executeHttpRefresh(
    silent = false,
    appIds: readonly string[] = this.contextService.selectedApplicationIds(),
  ): void {
    const seq = ++this.refreshSeq;
    const windowMinutes = this.contextService.getWindowMinutes();
    const bucketMinutes = this.contextService.getBucketMinutes?.() ?? null;
    const env = this.contextService.selectedEnvironment?.() ?? null;
    const { from, to } = this.contextService.getTimeWindow();

    if (!silent) {
      this.isRefreshing.set(true);
    }
    if (!this.overview()) {
      this.isLoading.set(true);
    }

    const timeSeriesParams: {
      applicationIds: readonly string[];
      windowMinutes: number;
      bucketMinutes: number | null;
      environment?: number | null;
      from?: string | null;
      to?: string | null;
    } = {
      applicationIds: appIds,
      windowMinutes,
      bucketMinutes,
    };
    if (env !== null) {
      timeSeriesParams.environment = env;
    }
    if (this.contextService.selectedTimeRange() === 'custom') {
      timeSeriesParams.from = from;
      timeSeriesParams.to = to;
    }

    let timeSeriesFailedMessage: string | null = null;

    this.httpRefreshSub?.unsubscribe();
    this.httpRefreshSub = forkJoin({
      overview: this.telemetryService.getOverview({
        applicationIds: appIds,
        environment: env,
        from,
        to,
        windowMinutes,
      }),
      timeSeries: this.telemetryService.getTimeSeries(timeSeriesParams).pipe(
        catchError((err) => {
          timeSeriesFailedMessage = apiErrorMessage(err, 'Failed to load time-series charts.');
          return of(null);
        }),
      ),
      releases: (
        this.telemetryService.getReleases?.({
          applicationIds: appIds,
          environment: env,
          from,
          to,
          windowMinutes,
        }) ?? of([])
      ).pipe(catchError(() => of([]))),
      endpoints: (
        this.telemetryService.getEndpointLeaderboard?.({
          applicationIds: appIds,
          environment: env,
          from,
          to,
          sortBy: 'impact',
          page: 1,
          pageSize: 5,
        }) ?? of(null)
      ).pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ overview, timeSeries, releases, endpoints }) => {
          if (seq !== this.refreshSeq) {
            return;
          }
          this.overview.set(overview);
          if (timeSeriesFailedMessage) {
            this.timeSeriesError.set(timeSeriesFailedMessage);
          } else {
            this.timeSeriesError.set(null);
            if (timeSeries) {
              this.timeSeries.set(timeSeries);
            }
          }
          this.releases.set(releases);
          if (endpoints) {
            this.topEndpoints.set(endpoints.items);
          }
          this.isLoading.set(false);
          if (!silent) {
            this.isRefreshing.set(false);
          }
        },
        error: (err) => {
          if (seq !== this.refreshSeq) {
            return;
          }
          this.isLoading.set(false);
          if (!silent) {
            this.isRefreshing.set(false);
            this.snackBar.open(
              apiErrorMessage(err, 'Failed to load overview telemetry.'),
              'Close',
              {
                duration: 3000,
              },
            );
          }
        },
      });
  }

  private getInitialRefreshInterval(): number {
    try {
      if (typeof window !== 'undefined' && window.localStorage) {
        const stored = window.localStorage.getItem(this.refreshStorageKey);
        if (stored !== null) {
          const parsed = parseInt(stored, 10);
          if (REFRESH_OPTIONS.some((opt) => opt.value === parsed)) {
            return parsed;
          }
        }
      }
    } catch {
      // Ignore storage errors in restricted contexts
    }
    return 15;
  }

  selectAppContext(appId: string): void {
    this.contextService.setApplication?.(appId);
  }

  openRegisterApplication(): void {
    const ref = this.dialog.open(ApplicationDialogComponent, { width: '520px' });
    ref.afterClosed().subscribe((created: ApplicationDto | null) => {
      if (created) {
        this.contextService.loadApplications();
        this.loadOverview();
        this.snackBar.open(`Registered ${created.name}.`, 'Close', { duration: 2500 });
      }
    });
  }
}
