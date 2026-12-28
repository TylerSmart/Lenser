import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { SecurityRadarOverviewDto } from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SecurityService } from '../../../core/services/security/security.service';
import { BlocklistExportDialogComponent } from '../blocklist-export-dialog/blocklist-export-dialog.component';

@Component({
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatTableModule,
  ],
  selector: 'app-security-radar-page',
  templateUrl: './security-radar-page.component.html',
  styleUrl: './security-radar-page.component.scss',
})
export class SecurityRadarPageComponent {
  private readonly securityService = inject(SecurityService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog, { optional: true });
  private readonly snackBar = inject(MatSnackBar);

  protected readonly ipColumns = ['clientIp', 'events', 'tags', 'latest', 'trace'] as const;
  protected readonly pathColumns = ['path', 'hits', 'tags'] as const;

  protected readonly radar = signal<SecurityRadarOverviewDto | null>(null);
  protected readonly isLoading = signal(true);

  protected readonly ipsPageIndex = signal(0);
  protected readonly ipsPageSize = signal(10);
  protected readonly pagedOffendingIps = computed(() => {
    const list = this.radar()?.topOffendingIps ?? [];
    const start = this.ipsPageIndex() * this.ipsPageSize();
    return list.slice(start, start + this.ipsPageSize());
  });

  protected readonly pathsPageIndex = signal(0);
  protected readonly pathsPageSize = signal(10);
  protected readonly pagedTargetedPaths = computed(() => {
    const list = this.radar()?.targetedPaths ?? [];
    const start = this.pathsPageIndex() * this.pathsPageSize();
    return list.slice(start, start + this.pathsPageSize());
  });

  constructor() {
    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const range = this.contextService.selectedTimeRange();
      void range;
      untracked(() => this.loadRadar(appIds));
    });
  }

  onIpsPageChange(event: PageEvent): void {
    this.ipsPageIndex.set(event.pageIndex);
    this.ipsPageSize.set(event.pageSize);
  }

  onPathsPageChange(event: PageEvent): void {
    this.pathsPageIndex.set(event.pageIndex);
    this.pathsPageSize.set(event.pageSize);
  }

  openBlocklistExport(): void {
    const ips = this.radar()?.topOffendingIps.map((i) => i.clientIp) ?? [];
    this.dialog?.open(BlocklistExportDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      data: { ips },
    });
  }

  loadRadar(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    this.securityService
      .getRadarOverview({
        applicationIds: appIds,
        windowMinutes: this.contextService.getWindowMinutes(),
      })
      .subscribe({
        next: (data) => {
          this.radar.set(data);
          this.ipsPageIndex.set(0);
          this.pathsPageIndex.set(0);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load security radar.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }
}
