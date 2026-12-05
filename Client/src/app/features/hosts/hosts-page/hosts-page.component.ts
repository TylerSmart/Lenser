import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { HostNodeSummaryDto, formatHostRoleLabel } from '../../../core/models/observability.models';
import { HostService } from '../../../core/services/host/host.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';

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
  selector: 'app-hosts-page',
  templateUrl: './hosts-page.component.html',
  styleUrl: './hosts-page.component.scss',
})
export class HostsPageComponent {
  private readonly hostService = inject(HostService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatRole = formatHostRoleLabel;

  protected readonly hosts = signal<readonly HostNodeSummaryDto[]>([]);
  protected readonly isLoading = signal(true);
  protected readonly roleFilter = signal<number | null>(null);
  protected readonly onlineOnly = signal(false);
  protected readonly showAgentSetup = signal(false);

  protected readonly stats = computed(() => {
    const all = this.hosts();
    return {
      total: all.length,
      online: all.filter((h) => h.isOnline).length,
      withGpus: all.filter((h) => h.gpuCount > 0).length,
      totalGpus: all.reduce((sum, h) => sum + h.gpuCount, 0),
    };
  });

  protected readonly currentOrigin =
    typeof globalThis.location !== 'undefined'
      ? globalThis.location.origin
      : 'https://lenser.local';

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const role = this.roleFilter();
      const online = this.onlineOnly();
      this.loadHosts(appId, role, online);
    });
  }

  loadHosts(
    appId = this.contextService.selectedApplicationId(),
    role = this.roleFilter(),
    online = this.onlineOnly(),
  ): void {
    this.isLoading.set(true);
    this.hostService.getHosts({ applicationId: appId, role, onlineOnly: online }).subscribe({
      next: (items) => {
        this.hosts.set(items);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load hosts.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  onRoleChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement).value;
    this.roleFilter.set(raw === '' ? null : Number(raw));
  }

  toggleOnlineOnly(): void {
    this.onlineOnly.update((v) => !v);
  }

  toggleAgentSetup(): void {
    this.showAgentSetup.update((v) => !v);
  }
}
