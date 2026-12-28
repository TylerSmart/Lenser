import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { HostNodeSummaryDto, formatHostRoleLabel } from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    MatSelectModule,
  ],
  selector: 'app-hosts-page',
  templateUrl: './hosts-page.component.html',
  styleUrl: './hosts-page.component.scss',
})
export class HostsPageComponent {
  private readonly hostService = inject(HostService);
  private readonly authService = inject(AuthService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  protected readonly liveTailService = inject(LiveTailService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatRole = formatHostRoleLabel;

  protected readonly hosts = signal<readonly HostNodeSummaryDto[]>([]);
  protected readonly isLoading = signal(true);
  protected readonly isPruning = signal(false);
  protected readonly roleFilter = signal<number | null>(null);
  protected readonly onlineOnly = signal(false);
  protected readonly showAgentSetup = signal(false);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));

  protected readonly stats = computed(() => {
    const all = this.hosts();
    return {
      total: all.length,
      online: all.filter((h) => h.isOnline).length,
      offline: all.filter((h) => !h.isOnline).length,
      withGpus: all.filter((h) => h.gpuCount > 0).length,
      totalGpus: all.reduce((sum, h) => sum + h.gpuCount, 0),
    };
  });

  protected readonly currentOrigin =
    typeof globalThis.location !== 'undefined'
      ? globalThis.location.origin
      : 'https://lenser.local';

  constructor() {
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      if (appId) {
        this.contextService.setApplication?.(appId);
      }
    });

    void this.liveTailService.connect();

    this.liveTailService.hostMetric$.pipe(takeUntilDestroyed()).subscribe((update) => {
      const summary = update.summary;
      const appIds = this.contextService.selectedApplicationIds();
      const role = this.roleFilter();
      const online = this.onlineOnly();
      const matchesFilters =
        (appIds.length === 0 ||
          (!!summary.applicationId && appIds.includes(summary.applicationId))) &&
        (role === null || this.matchesRole(summary.role, role)) &&
        (!online || summary.isOnline);

      this.hosts.update((curr) => {
        const idx = curr.findIndex((h) => h.id === summary.id);
        if (idx >= 0) {
          if (!matchesFilters) {
            return curr.filter((h) => h.id !== summary.id);
          }
          const copy = [...curr];
          copy[idx] = summary;
          return copy;
        }
        if (matchesFilters && !this.isLoading()) {
          return [summary, ...curr];
        }
        return curr;
      });
    });

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const role = this.roleFilter();
      const online = this.onlineOnly();
      this.loadHosts(appIds, role, online);
    });
  }

  private matchesRole(roleValue: number | string, expectedRole: number): boolean {
    if (typeof roleValue === 'number') {
      return roleValue === expectedRole;
    }
    return expectedRole === 0 ? roleValue === 'DotNetApi' : roleValue === 'HostAgent';
  }

  loadHosts(
    appIds: readonly string[] = this.contextService.selectedApplicationIds(),
    role = this.roleFilter(),
    online = this.onlineOnly(),
  ): void {
    this.isLoading.set(true);
    this.hostService.getHosts({ applicationIds: appIds, role, onlineOnly: online }).subscribe({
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

  async copySnippet(text: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2400 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }

  get dotnetAgentSnippet(): string {
    return `dotnet tool install --global TylerSmart.Lenser.Agent\nlenser-agent --endpoint ${this.currentOrigin} --key lns_in_YOUR_KEY --host-name ollama-gpu-01`;
  }

  get dockerAgentSnippet(): string {
    return `docker run -d --name lenser-agent --gpus all --restart unless-stopped \\\n  -e LENSER_ENDPOINT=${this.currentOrigin} \\\n  -e LENSER_INGESTION_KEY=lns_in_YOUR_KEY \\\n  -e LENSER_HOST_NAME=truenas-scale \\\n  ghcr.io/tylersmart/lenser-agent:latest`;
  }

  pruneOfflineHosts(): void {
    if (this.isPruning()) return;

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Prune Offline Hosts',
        message:
          'Remove all offline host instances (missed 2m heartbeat) and their historical metric samples? Existing logs and requests are preserved.',
        confirmText: 'Prune Offline',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.isPruning.set(true);
      this.hostService
        .pruneOfflineHosts(null, this.contextService.selectedApplicationIds())
        .subscribe({
          next: (res) => {
            this.isPruning.set(false);
            this.snackBar.open(`Pruned ${res.deletedCount} offline host(s).`, 'Close', {
              duration: 2800,
            });
            this.loadHosts();
          },
          error: (err) => {
            this.isPruning.set(false);
            this.snackBar.open(apiErrorMessage(err, 'Failed to prune offline hosts.'), 'Close', {
              duration: 3000,
            });
          },
        });
    });
  }
}
