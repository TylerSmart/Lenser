import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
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
  SyntheticMonitorSummaryDto,
  formatSyntheticStatusLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { MonitorDialogComponent } from '../monitor-dialog/monitor-dialog.component';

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
  ],
  selector: 'app-monitors-page',
  templateUrl: './monitors-page.component.html',
  styleUrl: './monitors-page.component.scss',
})
export class MonitorsPageComponent {
  private readonly syntheticsService = inject(SyntheticsService);
  private readonly authService = inject(AuthService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatSyntheticStatusLabel;

  protected readonly monitors = signal<readonly SyntheticMonitorSummaryDto[]>([]);
  protected readonly isLoading = signal(true);
  protected readonly runningCheckIds = signal<ReadonlySet<string>>(new Set());

  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  protected readonly kpis = computed(() => {
    const all = this.monitors();
    return {
      total: all.length,
      up: all.filter((m) => this.formatStatus(m.lastStatus) === 'Up').length,
      failing: all.filter((m) => {
        const st = this.formatStatus(m.lastStatus);
        return st === 'Down' || st === 'Degraded';
      }).length,
      expiringSsl: all.filter(
        (m) => m.sslDaysRemaining !== null && m.sslDaysRemaining <= (m.sslWarningDays ?? 14),
      ).length,
    };
  });

  constructor() {
    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      untracked(() => this.loadMonitors(appIds));
    });
  }

  loadMonitors(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    this.syntheticsService.getMonitors(null, appIds).subscribe({
      next: (list) => {
        this.monitors.set(list);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load synthetic monitors.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  openCreateDialog(): void {
    const ref = this.dialog.open(MonitorDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
    });
    ref.afterClosed().subscribe((saved: SyntheticMonitorSummaryDto | null) => {
      if (saved) {
        this.snackBar.open(`Created monitor "${saved.name}".`, 'Close', { duration: 2500 });
        this.loadMonitors();
      }
    });
  }

  openEditDialog(monitor: SyntheticMonitorSummaryDto): void {
    const ref = this.dialog.open(MonitorDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: { monitor },
    });
    ref.afterClosed().subscribe((saved: SyntheticMonitorSummaryDto | null) => {
      if (saved) {
        this.snackBar.open(`Updated monitor "${saved.name}".`, 'Close', { duration: 2500 });
        this.loadMonitors();
      }
    });
  }

  runCheckNow(monitor: SyntheticMonitorSummaryDto): void {
    this.runningCheckIds.update((prev) => new Set(prev).add(monitor.id));
    this.syntheticsService.runCheck(monitor.id).subscribe({
      next: (pt) => {
        this.runningCheckIds.update((prev) => {
          const next = new Set(prev);
          next.delete(monitor.id);
          return next;
        });
        this.snackBar.open(
          `${monitor.name}: ${this.formatStatus(pt.status)} (${Math.round(pt.latencyMs).toLocaleString('en-US')} ms)`,
          'Close',
          { duration: 2800 },
        );
        this.loadMonitors();
      },
      error: (err) => {
        this.runningCheckIds.update((prev) => {
          const next = new Set(prev);
          next.delete(monitor.id);
          return next;
        });
        this.snackBar.open(apiErrorMessage(err, 'Failed to run check.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  deleteMonitor(monitor: SyntheticMonitorSummaryDto): void {
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: `Delete monitor "${monitor.name}"?`,
        message: 'Removes this synthetic check configuration and all historical probe samples.',
        confirmText: 'Delete Monitor',
        isDestructive: true,
      },
    });
    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.syntheticsService.deleteMonitor(monitor.id).subscribe({
        next: () => {
          this.snackBar.open(`Deleted monitor "${monitor.name}".`, 'Close', { duration: 2400 });
          this.loadMonitors();
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to delete monitor.'), 'Close', {
            duration: 3000,
          });
        },
      });
    });
  }

  isRunningCheck(id: string): boolean {
    return this.runningCheckIds().has(id);
  }
}
