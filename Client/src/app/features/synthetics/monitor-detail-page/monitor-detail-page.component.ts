import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  SyntheticMonitorDetailDto,
  formatSyntheticStatusLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';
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
    MatProgressSpinnerModule,
    MatTableModule,
    TelemetryChartComponent,
  ],
  selector: 'app-monitor-detail-page',
  templateUrl: './monitor-detail-page.component.html',
  styleUrl: './monitor-detail-page.component.scss',
})
export class MonitorDetailPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly syntheticsService = inject(SyntheticsService);
  private readonly authService = inject(AuthService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatSyntheticStatusLabel;
  protected readonly checkColumns = [
    'timestamp',
    'status',
    'statusCode',
    'latencyMs',
    'sslDaysRemaining',
    'errorMessage',
  ] as const;

  protected readonly detail = signal<SyntheticMonitorDetailDto | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly isChecking = signal(false);
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  protected readonly chartLabels = computed(() =>
    [...(this.detail()?.checkHistory ?? [])].reverse().map((c) =>
      new Date(c.timestamp).toLocaleTimeString(undefined, {
        hour: 'numeric',
        minute: '2-digit',
      }),
    ),
  );

  protected readonly chartDatasets = computed<readonly TelemetryChartDataset[]>(() => [
    {
      label: 'Response Time',
      data: [...(this.detail()?.checkHistory ?? [])].reverse().map((c) => c.latencyMs),
      colorRole: 'primary',
      fill: true,
      unit: ' ms',
    },
  ]);

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id');
      if (id) {
        this.loadDetail(id);
      }
    });
  }

  loadDetail(id = this.detail()?.monitor.id ?? this.route.snapshot.paramMap.get('id') ?? ''): void {
    if (!id) return;
    this.isLoading.set(true);
    this.syntheticsService.getMonitorDetail(id, 24).subscribe({
      next: (data) => {
        this.detail.set(data);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load monitor details.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  runCheckNow(): void {
    const id = this.detail()?.monitor.id;
    if (!id || this.isChecking()) return;
    this.isChecking.set(true);
    this.syntheticsService.runCheck(id).subscribe({
      next: (pt) => {
        this.isChecking.set(false);
        this.snackBar.open(
          `Probe complete: ${this.formatStatus(pt.status)} (${pt.latencyMs.toFixed(0)} ms)`,
          'Close',
          { duration: 2500 },
        );
        this.loadDetail(id);
      },
      error: (err) => {
        this.isChecking.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Probe execution failed.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }
}
