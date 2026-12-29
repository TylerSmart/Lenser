import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSortModule, Sort } from '@angular/material/sort';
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
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatSortModule,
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
  protected readonly sortState = signal<Sort>({ active: '', direction: '' });
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(25);
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  protected readonly sortedHistory = computed(() => {
    const items = [...(this.detail()?.checkHistory ?? [])];
    const { active, direction } = this.sortState();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'timestamp':
          return (Date.parse(a.timestamp) - Date.parse(b.timestamp)) * factor;
        case 'status':
          return this.formatStatus(a.status).localeCompare(this.formatStatus(b.status)) * factor;
        case 'statusCode':
          return ((a.statusCode ?? -1) - (b.statusCode ?? -1)) * factor;
        case 'latencyMs':
          return (a.latencyMs - b.latencyMs) * factor;
        case 'sslDaysRemaining':
          return ((a.sslDaysRemaining ?? -1) - (b.sslDaysRemaining ?? -1)) * factor;
        case 'errorMessage':
          return (a.errorMessage ?? '').localeCompare(b.errorMessage ?? '') * factor;
        default:
          return 0;
      }
    });
  });

  protected readonly pagedHistory = computed(() => {
    const items = this.sortedHistory();
    const start = this.pageIndex() * this.pageSize();
    return items.slice(start, start + this.pageSize());
  });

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
        this.pageIndex.set(0);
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
          `Probe complete: ${this.formatStatus(pt.status)} (${Math.round(pt.latencyMs).toLocaleString('en-US')} ms)`,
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

  onSortChange(sort: Sort): void {
    this.sortState.set(sort);
    this.pageIndex.set(0);
  }

  onPageChange(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
  }
}
