import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  HostNodeDetailDto,
  formatHostRoleLabel,
  resolveEffectiveHostName,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  TelemetryChartComponent,
  TelemetryChartDataset,
} from '../../../shared/components/telemetry-chart/telemetry-chart.component';
import {
  HostGroupDialogComponent,
  HostGroupDialogData,
} from '../host-group-dialog/host-group-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatButtonToggleModule,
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
  private readonly authService = inject(AuthService);
  protected readonly liveTailService = inject(LiveTailService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatRole = formatHostRoleLabel;

  protected readonly detail = signal<HostNodeDetailDto | null>(null);
  protected readonly gpuChartMode = signal<'utilization' | 'thermal'>('utilization');
  protected readonly isLoading = signal(true);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  private readonly hostId = signal<string | null>(null);

  protected readonly effectiveHostName = computed(() => {
    const d = this.detail();
    return d ? resolveEffectiveHostName(d.summary) : '';
  });

  protected readonly hasGpuThermal = computed(() =>
    (this.detail()?.recentMetrics ?? []).some((p) =>
      p.gpus.some((g) => g.temperatureC !== null || g.powerDrawWatts !== null),
    ),
  );

  protected readonly chartLabels = computed(() => {
    const windowMinutes = this.contextService.getWindowMinutes?.() ?? 60;
    const bucketMinutes = this.contextService.getBucketMinutes?.() ?? null;
    const isBucketed = (bucketMinutes !== null && bucketMinutes > 0) || windowMinutes > 60;
    const showDate = windowMinutes > 1440;
    return (this.detail()?.recentMetrics ?? []).map((p) => {
      const dt = new Date(p.timestamp);
      if (showDate) {
        return dt.toLocaleString(undefined, {
          month: 'short',
          day: 'numeric',
          hour: '2-digit',
          minute: '2-digit',
        });
      }
      if (isBucketed) {
        return dt.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
      }
      return dt.toLocaleTimeString(undefined, {
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
      });
    });
  });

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

  protected readonly gpuThermalDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const pts = this.detail()?.recentMetrics ?? [];
    return [
      {
        label: 'Max GPU Temp (°C)',
        data: pts.map((p) => {
          const vals = p.gpus.map((g) => g.temperatureC).filter((v): v is number => v !== null);
          return vals.length > 0 ? Math.max(...vals) : null;
        }),
        colorRole: 'error',
        fill: true,
        unit: ' °C',
      },
      {
        label: 'Max GPU Power (W)',
        data: pts.map((p) => {
          const vals = p.gpus.map((g) => g.powerDrawWatts).filter((v): v is number => v !== null);
          return vals.length > 0 ? Math.max(...vals) : null;
        }),
        colorRole: 'secondary',
        dashed: true,
        unit: ' W',
      },
    ];
  });

  constructor() {
    void this.liveTailService.connect();

    this.liveTailService.hostMetric$.pipe(takeUntilDestroyed()).subscribe((update) => {
      const windowMinutes = this.contextService.getWindowMinutes?.() ?? 60;
      const bucketMinutes = this.contextService.getBucketMinutes?.() ?? null;
      const isBucketed = (bucketMinutes !== null && bucketMinutes > 0) || windowMinutes > 60;
      const effectiveBucketMinutes = isBucketed
        ? (bucketMinutes ?? this.contextService.getEffectiveBucketMinutes?.() ?? 60)
        : 0;
      const stepMs = effectiveBucketMinutes > 0 ? effectiveBucketMinutes * 60_000 : 0;

      this.detail.update((curr) => {
        if (!curr) {
          return curr;
        }

        const updatedSiblings = curr.siblingInstances?.map((s) =>
          s.id === update.summary.id ? update.summary : s,
        );

        if (curr.summary.id !== update.summary.id) {
          if (updatedSiblings?.some((s) => s.id === update.summary.id)) {
            return {
              ...curr,
              siblingInstances: updatedSiblings,
            };
          }
          return curr;
        }

        const existingMetrics = curr.recentMetrics;
        let updatedMetrics: typeof existingMetrics;
        if (stepMs > 0) {
          const tsMs = Date.parse(update.point.timestamp);
          const bucketStartMs = tsMs - (tsMs % stepMs);
          const bucketPoint = { ...update.point, timestamp: new Date(bucketStartMs).toISOString() };
          const lastMs =
            existingMetrics.length > 0
              ? Date.parse(existingMetrics[existingMetrics.length - 1].timestamp)
              : NaN;
          const sameBucket = !Number.isNaN(lastMs) && lastMs - (lastMs % stepMs) === bucketStartMs;
          updatedMetrics = sameBucket
            ? [...existingMetrics.slice(0, -1), bucketPoint]
            : [...existingMetrics, bucketPoint];
        } else {
          const alreadyRecorded =
            existingMetrics.length > 0 &&
            existingMetrics[existingMetrics.length - 1].timestamp === update.point.timestamp;
          updatedMetrics = alreadyRecorded
            ? [...existingMetrics.slice(0, -1), update.point]
            : [...existingMetrics, update.point].slice(-240);
        }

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
          siblingInstances: updatedSiblings ?? curr.siblingInstances,
        };
      });
    });

    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.hostId.set(params.get('id'));
    });

    effect(() => {
      const id = this.hostId();
      const range = this.contextService.selectedTimeRange();
      const granularity = this.contextService.selectedGranularity?.() ?? 'auto';
      void range;
      void granularity;
      if (id) {
        untracked(() => {
          this.loadHost(id);
        });
      }
    });
  }

  loadHost(id = this.hostId() ?? this.route.snapshot.paramMap.get('id') ?? ''): void {
    if (!id) return;
    this.isLoading.set(true);
    const windowMinutes = this.contextService.getWindowMinutes();
    const bucketMinutes = this.contextService.getBucketMinutes?.() ?? null;
    this.hostService.getHostDetail(id, windowMinutes, bucketMinutes).subscribe({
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

  openHostGroupDialog(): void {
    const current = this.detail();
    if (!current) return;

    this.hostService.getHosts().subscribe({
      next: (allHosts) => {
        const defaultName =
          current.summary.physicalHostName?.trim() ||
          (current.summary.hostName.toLowerCase().endsWith('-container')
            ? ''
            : current.summary.hostName);
        const preselected = (current.siblingInstances ?? [current.summary]).map((s) => s.id);
        const ref = this.dialog.open(HostGroupDialogComponent, {
          width: '560px',
          maxWidth: '95vw',
          data: {
            allHosts,
            preselectedHostIds: preselected,
            initialPhysicalHostName: defaultName,
          } satisfies HostGroupDialogData,
        });

        ref.afterClosed().subscribe((result) => {
          if (result) {
            const msg = result.physicalHostName
              ? `Grouped ${result.updatedCount} host(s) under "${result.physicalHostName}".`
              : `Ungrouped ${result.updatedCount} host(s).`;
            this.snackBar.open(msg, 'Close', { duration: 3000 });
            this.loadHost();
          }
        });
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to load hosts.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  deleteHost(): void {
    const current = this.detail();
    if (!current) return;

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: `Remove host "${current.summary.hostName}"?`,
        message:
          'Deletes this host node record and its hardware metric samples. Existing logs and requests remain detached.',
        confirmText: 'Delete Host',
        isDestructive: true,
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
