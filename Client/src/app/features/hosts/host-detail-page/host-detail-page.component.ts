import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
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
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';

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
  ],
  selector: 'app-host-detail-page',
  templateUrl: './host-detail-page.component.html',
  styleUrl: './host-detail-page.component.scss',
})
export class HostDetailPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly hostService = inject(HostService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatRole = formatHostRoleLabel;

  protected readonly detail = signal<HostNodeDetailDto | null>(null);
  protected readonly isLoading = signal(true);

  protected readonly cpuPolyline = computed(() =>
    this.buildPolyline((p) => p.cpuPercent, 480, 110),
  );
  protected readonly ramPolyline = computed(() =>
    this.buildPolyline((p) => p.ramPercent, 480, 110),
  );

  constructor() {
    this.route.paramMap.subscribe((params) => {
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

  private buildPolyline(
    selector: (p: HostNodeDetailDto['recentMetrics'][number]) => number,
    width: number,
    height: number,
  ): string {
    const pts = this.detail()?.recentMetrics ?? [];
    if (pts.length === 0) return '';
    if (pts.length === 1) {
      const y = height - 8 - (Math.min(100, Math.max(0, selector(pts[0]))) / 100) * (height - 16);
      return `4,${y.toFixed(1)} ${width - 4},${y.toFixed(1)}`;
    }
    return pts
      .map((p, idx) => {
        const x = 4 + (idx / (pts.length - 1)) * (width - 8);
        const y = height - 8 - (Math.min(100, Math.max(0, selector(p))) / 100) * (height - 16);
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(' ');
  }
}
