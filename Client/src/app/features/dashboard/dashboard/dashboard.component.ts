import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  ObservabilityOverviewDto,
  TelemetryTimeSeriesDto,
  formatEnvironmentLabel,
  formatHealthLabel,
  formatLogLevelLabel,
  healthSignalIcon,
} from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import {
  TelemetryChartComponent,
  TelemetryChartDataset,
} from '../../../shared/components/telemetry-chart/telemetry-chart.component';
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
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatEnv = formatEnvironmentLabel;
  protected readonly formatHealth = formatHealthLabel;
  protected readonly formatLevel = formatLogLevelLabel;
  protected readonly signalIcon = healthSignalIcon;

  protected readonly overview = signal<ObservabilityOverviewDto | null>(null);
  protected readonly timeSeries = signal<TelemetryTimeSeriesDto | null>(null);
  protected readonly isLoading = signal(true);

  protected readonly chartLabels = computed(() => {
    const series = this.timeSeries();
    const pts = series?.points ?? [];
    const showDate = (series?.windowMinutes ?? 60) > 1440;
    return pts.map((p) => {
      const dt = new Date(p.bucketStart);
      if (showDate) {
        return dt.toLocaleString(undefined, {
          month: 'short',
          day: 'numeric',
          hour: '2-digit',
          minute: '2-digit',
        });
      }
      return dt.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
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
