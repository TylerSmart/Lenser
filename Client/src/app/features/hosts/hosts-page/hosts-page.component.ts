import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  HostNodeSummaryDto,
  formatHostRoleLabel,
  normalizeHostGroupKey,
  resolveEffectiveHostName,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  HostGroupDialogComponent,
  HostGroupDialogData,
} from '../host-group-dialog/host-group-dialog.component';

export interface PhysicalHostGroup {
  readonly key: string;
  readonly displayName: string;
  readonly primary: HostNodeSummaryDto;
  readonly instances: readonly HostNodeSummaryDto[];
  readonly isOnline: boolean;
  readonly cpuPercent: number | null;
  readonly ramPercent: number | null;
  readonly diskUsedPercent: number | null;
  readonly gpuCount: number;
  readonly maxGpuUtilizationPercent: number | null;
  readonly maxGpuVramPercent: number | null;
  readonly cpuModel: string | null;
  readonly logicalCores: number | null;
  readonly totalMemoryMb: number | null;
  readonly lastHeartbeatAt: string | null;
}

export interface ColocatedHostSuggestion {
  readonly hostIds: readonly string[];
  readonly groupCount: number;
  readonly containerCount: number;
  readonly suggestedName: string;
  readonly cpuModel: string;
  readonly logicalCores: number;
  readonly totalMemoryMb: number;
}

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatRippleModule,
    MatFormFieldModule,
    MatIconModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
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

  protected readonly groupedHosts = computed<readonly PhysicalHostGroup[]>(() => {
    const all = this.hosts();
    const buckets = new Map<string, HostNodeSummaryDto[]>();

    for (const host of all) {
      const key = normalizeHostGroupKey(host);
      const list = buckets.get(key);
      if (list) {
        list.push(host);
      } else {
        buckets.set(key, [host]);
      }
    }

    const groups: PhysicalHostGroup[] = [];
    for (const [key, list] of buckets) {
      const instances = [...list].sort((a, b) => {
        if (a.isOnline !== b.isOnline) return a.isOnline ? -1 : 1;
        const aAgent = this.matchesRole(a.role, 1) ? 1 : 0;
        const bAgent = this.matchesRole(b.role, 1) ? 1 : 0;
        if (aAgent !== bAgent) return bAgent - aAgent;
        const aLabel = a.applicationName || a.instanceId;
        const bLabel = b.applicationName || b.instanceId;
        return aLabel.localeCompare(bLabel) || a.hostName.localeCompare(b.hostName);
      });

      const primary =
        instances.find((h) => h.isOnline && this.matchesRole(h.role, 1)) ??
        instances.find((h) => h.isOnline) ??
        instances[0];

      const freshestMachine = [...instances].sort((a, b) => {
        if (a.isOnline !== b.isOnline) return a.isOnline ? -1 : 1;
        const aTime = a.lastHeartbeatAt ? Date.parse(a.lastHeartbeatAt) : 0;
        const bTime = b.lastHeartbeatAt ? Date.parse(b.lastHeartbeatAt) : 0;
        return bTime - aTime;
      })[0];

      const ramSource =
        instances.find((h) => h.isOnline && !h.containerMemoryLimitMb && h.ramPercent !== null) ??
        instances.find((h) => !h.containerMemoryLimitMb && h.ramPercent !== null) ??
        freshestMachine;

      const gpuSource =
        instances.find((h) => h.isOnline && h.gpuCount > 0) ??
        instances.find((h) => h.gpuCount > 0);

      const latestHeartbeat =
        instances
          .map((h) => h.lastHeartbeatAt)
          .filter((v): v is string => Boolean(v))
          .sort((a, b) => Date.parse(b) - Date.parse(a))[0] ?? null;

      groups.push({
        key,
        displayName: resolveEffectiveHostName(primary),
        primary,
        instances,
        isOnline: instances.some((h) => h.isOnline),
        cpuPercent: freshestMachine?.cpuPercent ?? primary.cpuPercent,
        ramPercent: ramSource?.ramPercent ?? primary.ramPercent,
        diskUsedPercent: freshestMachine?.diskUsedPercent ?? primary.diskUsedPercent,
        gpuCount: gpuSource?.gpuCount ?? 0,
        maxGpuUtilizationPercent: gpuSource?.maxGpuUtilizationPercent ?? null,
        maxGpuVramPercent: gpuSource?.maxGpuVramPercent ?? null,
        cpuModel: instances.find((h) => Boolean(h.cpuModel))?.cpuModel ?? primary.cpuModel ?? null,
        logicalCores:
          instances.find((h) => Boolean(h.logicalCores))?.logicalCores ??
          primary.logicalCores ??
          null,
        totalMemoryMb:
          instances.find((h) => !h.containerMemoryLimitMb && Boolean(h.totalMemoryMb))
            ?.totalMemoryMb ??
          instances.find((h) => Boolean(h.totalMemoryMb))?.totalMemoryMb ??
          primary.totalMemoryMb ??
          null,
        lastHeartbeatAt: latestHeartbeat,
      });
    }

    return groups.sort((a, b) => {
      if (a.isOnline !== b.isOnline) return a.isOnline ? -1 : 1;
      const aTime = a.lastHeartbeatAt ? Date.parse(a.lastHeartbeatAt) : 0;
      const bTime = b.lastHeartbeatAt ? Date.parse(b.lastHeartbeatAt) : 0;
      if (aTime !== bTime) return bTime - aTime;
      return a.displayName.localeCompare(b.displayName);
    });
  });

  protected readonly stats = computed(() => {
    const groups = this.groupedHosts();
    const allInstances = this.hosts();
    return {
      total: groups.length,
      totalInstances: allInstances.length,
      online: groups.filter((h) => h.isOnline).length,
      offlineInstances: allInstances.filter((h) => !h.isOnline).length,
      withGpus: groups.filter((h) => h.gpuCount > 0).length,
      totalGpus: groups.reduce((sum, h) => sum + h.gpuCount, 0),
    };
  });

  protected readonly colocatedSuggestion = computed<ColocatedHostSuggestion | null>(() => {
    if (!this.isAdmin()) {
      return null;
    }

    const groups = this.groupedHosts().filter(
      (g) => Boolean(g.cpuModel?.trim()) && Boolean(g.logicalCores) && Boolean(g.totalMemoryMb),
    );
    if (groups.length < 2) {
      return null;
    }

    const clusters: PhysicalHostGroup[][] = [];
    for (const g of groups) {
      const cpuKey = g.cpuModel!.trim().toLowerCase();
      const cores = g.logicalCores!;
      const memMb = g.totalMemoryMb!;

      const match = clusters.find((c) => {
        const rep = c[0];
        return (
          rep.cpuModel!.trim().toLowerCase() === cpuKey &&
          rep.logicalCores === cores &&
          Math.abs(rep.totalMemoryMb! - memMb) <= 64
        );
      });

      if (match) {
        match.push(g);
      } else {
        clusters.push([g]);
      }
    }

    const candidate = clusters
      .filter(
        (c) =>
          c.length >= 2 &&
          c.some((g) =>
            g.instances.some(
              (inst) =>
                this.matchesRole(inst.role, 0) ||
                inst.hostName.toLowerCase().endsWith('-container'),
            ),
          ),
      )
      .sort((a, b) => b.length - a.length)[0];

    if (!candidate) {
      return null;
    }

    const allClusterInstances = candidate.flatMap((g) => g.instances);
    const existingPhysicalName = allClusterInstances
      .map((i) => i.physicalHostName?.trim())
      .find((v): v is string => Boolean(v));

    return {
      hostIds: allClusterInstances.map((i) => i.id),
      groupCount: candidate.length,
      containerCount: allClusterInstances.length,
      suggestedName: existingPhysicalName ?? 'truenas-scale',
      cpuModel: candidate[0].cpuModel!,
      logicalCores: candidate[0].logicalCores!,
      totalMemoryMb: candidate[0].totalMemoryMb!,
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

  openGroupDialog(
    preselectedIds: readonly string[] = [],
    initialPhysicalHostName: string | null = null,
  ): void {
    const allHosts = this.hosts();
    if (allHosts.length === 0) {
      return;
    }

    const ref = this.dialog.open(HostGroupDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      data: {
        allHosts,
        preselectedHostIds: preselectedIds,
        initialPhysicalHostName,
      } satisfies HostGroupDialogData,
    });

    ref.afterClosed().subscribe((result) => {
      if (result) {
        const msg = result.physicalHostName
          ? `Grouped ${result.updatedCount.toLocaleString('en-US')} host(s) under "${result.physicalHostName}".`
          : `Ungrouped ${result.updatedCount.toLocaleString('en-US')} host(s).`;
        this.snackBar.open(msg, 'Close', { duration: 3000 });
        this.loadHosts();
      }
    });
  }

  openGroupDialogForGroup(group: PhysicalHostGroup): void {
    const initialName =
      group.primary.physicalHostName?.trim() ||
      (group.primary.hostName.toLowerCase().endsWith('-container') ? '' : group.displayName);
    this.openGroupDialog(
      group.instances.map((i) => i.id),
      initialName,
    );
  }

  openColocatedSuggestionDialog(): void {
    const suggestion = this.colocatedSuggestion();
    if (!suggestion) {
      return;
    }

    this.openGroupDialog(suggestion.hostIds, suggestion.suggestedName);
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
            this.snackBar.open(
              `Pruned ${res.deletedCount.toLocaleString('en-US')} offline host(s).`,
              'Close',
              {
                duration: 2800,
              },
            );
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
