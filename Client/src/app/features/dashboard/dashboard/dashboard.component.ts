import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  ObservabilityOverviewDto,
  TelemetryTimeSeriesDto,
  formatEnvironmentLabel,
  formatHealthLabel,
  formatLogLevelLabel,
} from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { ApplicationDialogComponent } from '../../applications/application-dialog/application-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-dashboard',
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.scss',
})
export class DashboardComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatEnv = formatEnvironmentLabel;
  protected readonly formatHealth = formatHealthLabel;
  protected readonly formatLevel = formatLogLevelLabel;

  protected readonly overview = signal<ObservabilityOverviewDto | null>(null);
  protected readonly timeSeries = signal<TelemetryTimeSeriesDto | null>(null);
  protected readonly isLoading = signal(true);

  protected readonly throughputBars = computed(() => {
    const pts = this.timeSeries()?.points ?? [];
    if (pts.length === 0) return [];
    const maxReqs = Math.max(1, ...pts.map((p) => p.requestCount));
    const width = 320;
    const step = width / pts.length;
    return pts.map((p, idx) => {
      const h = Math.max(2, (p.requestCount / maxReqs) * 76);
      const errH = p.http5xxCount > 0 ? Math.max(2, (p.http5xxCount / maxReqs) * 76) : 0;
      return {
        x: idx * step + 1,
        w: Math.max(2, step - 2),
        y: 84 - h,
        h,
        errY: 84 - errH,
        errH,
        title: `${new Date(p.bucketStart).toLocaleTimeString()}: ${p.requestCount} reqs, ${p.http5xxCount} 5xx`,
      };
    });
  });

  protected readonly p95Polyline = computed(() =>
    this.buildPolyline((p) => p.p95DurationMs, 320, 84),
  );
  protected readonly p50Polyline = computed(() =>
    this.buildPolyline((p) => p.p50DurationMs, 320, 84),
  );
  protected readonly cpuPolyline = computed(() =>
    this.buildPolyline((p) => p.avgCpuPercent, 320, 84, 100),
  );
  protected readonly ramPolyline = computed(() =>
    this.buildPolyline((p) => p.avgRamPercent, 320, 84, 100),
  );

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
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const range = this.contextService.selectedTimeRange();
      void range;
      this.loadOverview(appId);
    });
  }

  loadOverview(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    const windowMinutes = this.contextService.getWindowMinutes();

    this.telemetryService
      .getOverview({
        applicationId: appId,
        windowMinutes,
      })
      .subscribe({
        next: (data) => {
          this.overview.set(data);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load overview telemetry.'), 'Close', {
            duration: 3000,
          });
        },
      });

    this.telemetryService.getTimeSeries({ applicationId: appId, windowMinutes }).subscribe({
      next: (series) => this.timeSeries.set(series),
      error: () => {
        // Non-blocking for offline cached overview
      },
    });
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

  private buildPolyline(
    selector: (p: TelemetryTimeSeriesDto['points'][number]) => number,
    width: number,
    height: number,
    fixedMax?: number,
  ): string {
    const pts = this.timeSeries()?.points ?? [];
    if (pts.length === 0) return '';
    const values = pts.map(selector);
    const maxVal = fixedMax ?? Math.max(1, ...values);
    if (pts.length === 1) {
      const y = height - 6 - (values[0] / maxVal) * (height - 14);
      return `4,${y.toFixed(1)} ${width - 4},${y.toFixed(1)}`;
    }
    return values
      .map((v, idx) => {
        const x = 4 + (idx / (pts.length - 1)) * (width - 8);
        const y = height - 6 - (Math.min(maxVal, Math.max(0, v)) / maxVal) * (height - 14);
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(' ');
  }
}
