import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { HostNodeDetailDto, formatHostRoleLabel } from '../../../core/models/observability.models';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  TelemetryChartComponent,
  TelemetryChartDataset,
} from '../../../shared/components/telemetry-chart/telemetry-chart.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    TelemetryChartComponent,
  ],
  selector: 'app-host-detail-page',
  templateUrl: './host-detail-page.component.html',
  styleUrl: './host-detail-page.component.scss',
})
export class HostDetailPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly hostService = inject(HostService);
  protected readonly liveTailService = inject(LiveTailService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatRole = formatHostRoleLabel;

  protected readonly detail = signal<HostNodeDetailDto | null>(null);
  protected readonly isLoading = signal(true);

  protected readonly chartLabels = computed(() =>
    (this.detail()?.recentMetrics ?? []).map((p) =>
      new Date(p.timestamp).toLocaleTimeString(undefined, {
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
      }),
    ),
  );

  protected readonly cpuRamDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.detail()?.recentMetrics ?? [];
    const sets: TelemetryChartDataset[] = [
      {
        label: 'System CPU %',
        data: pts.map((p) => p.cpuPercent),
        colorRole: 'primary',
        fill: true,
        unit: '%',
      },
    ];
    if (pts.some((p) => p.processCpuPercent !== null)) {
      sets.push({
        label: 'Process CPU %',
        data: pts.map((p) => p.processCpuPercent),
        colorRole: 'secondary',
        unit: '%',
      });
    }
    sets.push({
      label: 'RAM %',
      data: pts.map((p) => p.ramPercent),
      colorRole: 'tertiary',
      dashed: true,
      unit: '%',
    });
    return sets;
  });

  protected readonly gpuHistoryDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.detail()?.recentMetrics ?? [];
    return [
      {
        label: 'Max GPU Compute %',
        data: pts.map((p) =>
          p.gpus.length > 0 ? Math.max(...p.gpus.map((g) => g.utilizationPercent)) : null,
        ),
        colorRole: 'primary',
        fill: true,
        unit: '%',
      },
      {
        label: 'Max GPU VRAM %',
        data: pts.map((p) =>
          p.gpus.length > 0 ? Math.max(...p.gpus.map((g) => g.vramPercent)) : null,
        ),
        colorRole: 'warning',
        dashed: true,
        unit: '%',
      },
    ];
  });

  constructor() {
    void this.liveTailService.connect();

    this.liveTailService.hostMetric$.pipe(takeUntilDestroyed()).subscribe((update) => {
      this.detail.update((curr) => {
        if (!curr || curr.summary.id !== update.summary.id) {
          return curr;
        }
        const existingMetrics = curr.recentMetrics;
        const alreadyRecorded =
          existingMetrics.length > 0 &&
          existingMetrics[existingMetrics.length - 1].timestamp === update.point.timestamp;
        const updatedMetrics = alreadyRecorded
          ? [...existingMetrics.slice(0, -1), update.point]
          : [...existingMetrics, update.point].slice(-240);

        return {
          summary: update.summary,
          ramUsedMb: update.point.ramUsedMb,
          containerMemoryLimitMb: update.point.containerMemoryLimitMb,
          containerCpuLimitCores: update.point.containerCpuLimitCores,
          gcHeapMb: update.point.gcHeapMb,
          gen0Collections: update.gen0Collections,
          gen1Collections: update.gen1Collections,
          gen2Collections: update.gen2Collections,
          threadPoolQueueLength: update.point.threadPoolQueueLength,
          gpus: update.gpus.length > 0 ? update.gpus : curr.gpus,
          recentMetrics: updatedMetrics,
        };
      });
    });

    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id');
      if (id) {
        this.loadHost(id);
      }
    });
  }

  loadHost(id = this.route.snapshot.paramMap.get('id') ?? ''): void {
    if (!id) return;
    this.isLoading.set(true);
    this.hostService.getHostDetail(id, this.contextService.getWindowMinutes()).subscribe({
      next: (data) => {
        this.detail.set(data);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load host detail.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  deleteHost(): void {
    const current = this.detail();
    if (!current) return;

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '400px',
      data: {
        title: `Remove host "${current.summary.hostName}"?`,
        message:
          'Deletes this host node record and its hardware metric samples. Existing logs and requests remain detached.',
        confirmLabel: 'Delete Host',
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.hostService.deleteHost(current.summary.id).subscribe({
        next: () => {
          this.snackBar.open(`Removed ${current.summary.hostName}.`, 'Close', { duration: 2500 });
          void this.router.navigateByUrl('/hosts');
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to delete host.'), 'Close', {
            duration: 3000,
          });
        },
      });
    });
  }
}
