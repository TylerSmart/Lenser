import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  AlarmIncidentDto,
  AlarmRuleDto,
  AlarmSilenceWindowDto,
  NotificationChannelDto,
  NotificationDeliveryLogDto,
  formatAlarmRuleTypeLabel,
  formatAlarmSeverityLabel,
  formatAlarmStatusLabel,
  formatNotificationChannelTypeLabel,
} from '../../../core/models/observability.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationChannelService } from '../../../core/services/notification-channel/notification-channel.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { PushNotificationService } from '../../../core/services/push-notification/push-notification.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { AlarmRuleDialogComponent } from '../alarm-rule-dialog/alarm-rule-dialog.component';
import { NotificationChannelDialogComponent } from '../notification-channel-dialog/notification-channel-dialog.component';

type AlarmsTab = 'incidents' | 'rules' | 'silences' | 'channels';

export interface EvidenceDeepLink {
  readonly label: string;
  readonly icon: string;
  readonly route: readonly string[];
  readonly queryParams?: Readonly<Record<string, string>>;
}

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatCheckboxModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSortModule,
    MatTableModule,
    MatTabsModule,
    MatTooltipModule,
  ],
  selector: 'app-alarms-page',
  templateUrl: './alarms-page.component.html',
  styleUrl: './alarms-page.component.scss',
})
export class AlarmsPageComponent {
  private readonly fb = inject(FormBuilder);
  private readonly accountService = inject(AccountService);
  private readonly alarmService = inject(AlarmService);
  private readonly authService = inject(AuthService);
  private readonly channelService = inject(NotificationChannelService);
  protected readonly contextService = inject(ObservabilityContextService);
  protected readonly pushService = inject(PushNotificationService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly silenceFormDir = viewChild<FormGroupDirective>('silenceFormDir');

  protected readonly availableApps = computed(() => this.contextService.applications?.() ?? []);

  protected readonly enabledPushDeviceCount = computed(
    () => this.pushService.subscriptions().filter((s) => s.isEnabled).length,
  );

  protected readonly formatSeverity = formatAlarmSeverityLabel;
  protected readonly formatStatus = formatAlarmStatusLabel;
  protected readonly formatRuleType = formatAlarmRuleTypeLabel;
  protected readonly formatChannelType = formatNotificationChannelTypeLabel;

  protected readonly pageSizeOptions = [10, 25, 50, 100];
  protected readonly baseIncidentColumns = [
    'severity',
    'incident',
    'scope',
    'status',
    'triggeredAt',
    'actions',
  ] as const;
  protected readonly incidentColumns = computed(() =>
    this.canOperate()
      ? (['select', ...this.baseIncidentColumns] as const)
      : this.baseIncidentColumns,
  );
  protected readonly ruleColumns = [
    'name',
    'ruleType',
    'severity',
    'thresholds',
    'state',
    'actions',
  ] as const;
  protected readonly deliveryColumns = [
    'subject',
    'channelName',
    'status',
    'responseSummary',
    'deliveredAt',
  ] as const;

  protected readonly activeTab = signal<AlarmsTab>('incidents');
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));
  protected readonly activeTabIndex = computed(() => {
    const t = this.activeTab();
    return t === 'rules' ? 1 : t === 'silences' ? 2 : t === 'channels' ? 3 : 0;
  });
  protected readonly highlightedIncidentId = signal<string | null>(null);
  protected readonly statusFilter = signal<number | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly isEvaluating = signal(false);
  protected readonly isBulkWorking = signal(false);
  protected readonly isSavingSilence = signal(false);

  protected readonly incidents = signal<readonly AlarmIncidentDto[]>([]);
  protected readonly incidentSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedIncidents = computed(() => {
    const items = [...this.incidents()];
    const { active, direction } = this.incidentSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'severity':
          return (this.severityRank(a.severity) - this.severityRank(b.severity)) * factor;
        case 'incident':
          return a.title.localeCompare(b.title) * factor;
        case 'scope': {
          const aScope = a.applicationName ?? a.hostName ?? '';
          const bScope = b.applicationName ?? b.hostName ?? '';
          return aScope.localeCompare(bScope) * factor;
        }
        case 'status':
          return this.formatStatus(a.status).localeCompare(this.formatStatus(b.status)) * factor;
        case 'triggeredAt':
          return (Date.parse(a.triggeredAt) - Date.parse(b.triggeredAt)) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly selectedIncidentIds = signal<ReadonlySet<string>>(new Set());
  protected readonly incidentsTotal = signal(0);
  protected readonly incidentsPageIndex = signal(0);
  protected readonly incidentsPageSize = signal(25);

  protected readonly rules = signal<readonly AlarmRuleDto[]>([]);
  protected readonly ruleSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedRules = computed(() => {
    const items = [...this.rules()];
    const { active, direction } = this.ruleSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'name':
          return a.name.localeCompare(b.name) * factor;
        case 'ruleType':
          return (
            this.formatRuleType(a.ruleType).localeCompare(this.formatRuleType(b.ruleType)) * factor
          );
        case 'severity':
          return (this.severityRank(a.severity) - this.severityRank(b.severity)) * factor;
        case 'thresholds':
          return (a.thresholdValue - b.thresholdValue) * factor;
        case 'state':
          return (Number(a.isEnabled) - Number(b.isEnabled)) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly silences = signal<readonly AlarmSilenceWindowDto[]>([]);
  protected readonly channels = signal<readonly NotificationChannelDto[]>([]);

  protected readonly deliveryLogs = signal<readonly NotificationDeliveryLogDto[]>([]);
  protected readonly deliverySort = signal<Sort>({ active: '', direction: '' });
  protected readonly deliveryPageIndex = signal(0);
  protected readonly deliveryPageSize = signal(10);
  protected readonly sortedDeliveryLogs = computed(() => {
    const items = [...this.deliveryLogs()];
    const { active, direction } = this.deliverySort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'subject':
          return a.subject.localeCompare(b.subject) * factor;
        case 'channelName':
          return a.channelName.localeCompare(b.channelName) * factor;
        case 'status':
          return (Number(a.success) - Number(b.success)) * factor;
        case 'responseSummary':
          return (a.responseSummary ?? '').localeCompare(b.responseSummary ?? '') * factor;
        case 'deliveredAt':
          return (Date.parse(a.deliveredAt) - Date.parse(b.deliveredAt)) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly pagedDeliveryLogs = computed(() => {
    const start = this.deliveryPageIndex() * this.deliveryPageSize();
    return this.sortedDeliveryLogs().slice(start, start + this.deliveryPageSize());
  });

  protected readonly silenceForm = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.minLength(2)]],
    durationMinutes: [60, [Validators.required, Validators.min(1), Validators.max(43200)]],
    applicationId: [''],
    alarmRuleId: [''],
    reason: [''],
  });

  protected readonly allVisibleIncidentsSelected = computed(() => {
    const list = this.incidents();
    const sel = this.selectedIncidentIds();
    return list.length > 0 && list.every((i) => sel.has(i.id));
  });

  constructor() {
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const incidentId = params.get('incidentId');
      const appId = params.get('appId');
      const tab = params.get('tab');
      const statusRaw = params.get('status');

      if (incidentId) {
        this.highlightedIncidentId.set(incidentId);
        this.activeTab.set('incidents');
      } else if (
        tab === 'incidents' ||
        tab === 'rules' ||
        tab === 'silences' ||
        tab === 'channels'
      ) {
        this.activeTab.set(tab);
      }

      if (statusRaw !== null) {
        this.statusFilter.set(statusRaw === '' || statusRaw === 'all' ? null : Number(statusRaw));
      }

      if (appId) {
        this.contextService.setApplication?.(appId);
      }
    });

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const status = this.statusFilter();
      untracked(() => {
        this.incidentsPageIndex.set(0);
        this.loadAll(appIds, status);
      });
    });
  }

  setTab(tab: AlarmsTab): void {
    this.activeTab.set(tab);
  }

  openPushNotificationsSettings(): void {
    this.accountService.openAccountSettingsDialog('notifications');
  }

  onTabIndexChange(index: number): void {
    this.activeTab.set(
      index === 1 ? 'rules' : index === 2 ? 'silences' : index === 3 ? 'channels' : 'incidents',
    );
  }

  onIncidentsPageChange(event: PageEvent): void {
    this.incidentsPageIndex.set(event.pageIndex);
    this.incidentsPageSize.set(event.pageSize);
    this.loadIncidents();
  }

  onDeliveryPageChange(event: PageEvent): void {
    this.deliveryPageIndex.set(event.pageIndex);
    this.deliveryPageSize.set(event.pageSize);
  }

  parseEvidenceLinks(inc: AlarmIncidentDto): EvidenceDeepLink[] {
    if (!inc.evidenceJson) return [];
    let parsed: Record<string, unknown>;
    try {
      const obj: unknown = JSON.parse(inc.evidenceJson);
      if (!obj || typeof obj !== 'object' || Array.isArray(obj)) return [];
      parsed = obj as Record<string, unknown>;
    } catch {
      return [];
    }

    const links: EvidenceDeepLink[] = [];
    const traceId = firstString(parsed, ['traceId', 'TraceId', 'sampleTraceId']);
    if (traceId) {
      links.push({ label: 'Open Trace', icon: 'account_tree', route: ['/traces', traceId] });
    }

    const issueId = firstString(parsed, ['issueId', 'IssueId']);
    if (issueId) {
      links.push({ label: 'View Issue', icon: 'bug_report', route: ['/issues', issueId] });
    }

    const hostId = firstString(parsed, ['hostNodeId', 'hostId', 'HostNodeId']) ?? inc.hostNodeId;
    if (hostId) {
      links.push({ label: 'View Host', icon: 'dns', route: ['/hosts', hostId] });
    }

    const clientIp = firstString(parsed, ['clientIp', 'ClientIp']);
    if (clientIp) {
      links.push({
        label: `Inspect IP (${clientIp})`,
        icon: 'shield',
        route: ['/explorer'],
        queryParams: { tab: 'requests', clientIp, threatOnly: 'true' },
      });
    }

    const monitorId = firstString(parsed, ['monitorId', 'MonitorId']);
    if (monitorId) {
      links.push({ label: 'View Monitor', icon: 'monitor_heart', route: ['/monitors', monitorId] });
    }

    return links;
  }

  toggleSelectIncident(id: string, checked: boolean): void {
    this.selectedIncidentIds.update((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  toggleSelectAllIncidents(checked: boolean): void {
    if (!checked) {
      this.selectedIncidentIds.set(new Set());
      return;
    }
    this.selectedIncidentIds.set(new Set(this.incidents().map((i) => i.id)));
  }

  clearIncidentSelection(): void {
    this.selectedIncidentIds.set(new Set());
  }

  bulkAcknowledge(): void {
    const ids = Array.from(this.selectedIncidentIds());
    if (ids.length === 0 || !this.alarmService.bulkAcknowledgeIncidents) return;
    this.isBulkWorking.set(true);
    this.alarmService.bulkAcknowledgeIncidents({ incidentIds: ids }).subscribe({
      next: (res) => {
        this.isBulkWorking.set(false);
        this.clearIncidentSelection();
        this.snackBar.open(
          `Acknowledged ${res.updatedCount.toLocaleString('en-US')} ${res.updatedCount === 1 ? 'incident' : 'incidents'}.`,
          'Close',
          { duration: 2500 },
        );
        this.loadAll();
      },
      error: (err) => {
        this.isBulkWorking.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to bulk acknowledge.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  bulkResolve(): void {
    const ids = Array.from(this.selectedIncidentIds());
    if (ids.length === 0 || !this.alarmService.bulkResolveIncidents) return;
    this.isBulkWorking.set(true);
    this.alarmService.bulkResolveIncidents({ incidentIds: ids }).subscribe({
      next: (res) => {
        this.isBulkWorking.set(false);
        this.clearIncidentSelection();
        this.snackBar.open(
          `Resolved ${res.updatedCount.toLocaleString('en-US')} ${res.updatedCount === 1 ? 'incident' : 'incidents'}.`,
          'Close',
          { duration: 2500 },
        );
        this.loadAll();
      },
      error: (err) => {
        this.isBulkWorking.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to bulk resolve.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  loadIncidents(
    appIds: readonly string[] = this.contextService.selectedApplicationIds(),
    status = this.statusFilter(),
  ): void {
    this.isLoading.set(true);
    this.alarmService
      .searchIncidents({
        applicationIds: appIds,
        status,
        page: this.incidentsPageIndex() + 1,
        pageSize: this.incidentsPageSize(),
      })
      .subscribe({
        next: (res) => {
          this.incidents.set(res.items);
          this.incidentsTotal.set(res.totalCount);
          const visibleIds = new Set(res.items.map((i) => i.id));
          this.selectedIncidentIds.update((prev) => {
            const next = new Set<string>();
            for (const id of prev) {
              if (visibleIds.has(id)) next.add(id);
            }
            return next;
          });
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load alarm incidents.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  loadAll(
    appIds: readonly string[] = this.contextService.selectedApplicationIds(),
    status = this.statusFilter(),
  ): void {
    this.loadIncidents(appIds, status);

    this.alarmService.getRules(null, appIds).subscribe({
      next: (rules) => this.rules.set(rules),
    });

    this.alarmService.getSilences?.().subscribe({
      next: (silences) => this.silences.set(silences),
    });

    if (this.isAdmin()) {
      this.channelService.getChannels().subscribe({
        next: (channels) => this.channels.set(channels),
      });

      this.channelService.getDeliveryLogs(null, 50).subscribe({
        next: (logs) => {
          this.deliveryLogs.set(logs);
          this.deliveryPageIndex.set(0);
        },
      });
      void this.pushService.loadState();
    } else {
      this.channels.set([]);
      this.deliveryLogs.set([]);
    }
  }

  setSilencePresetDuration(minutes: number): void {
    this.silenceForm.controls.durationMinutes.setValue(minutes);
  }

  createSilence(): void {
    if (this.silenceForm.invalid || this.isSavingSilence() || !this.alarmService.createSilence) {
      this.silenceForm.markAllAsTouched();
      return;
    }
    const raw = this.silenceForm.getRawValue();
    this.isSavingSilence.set(true);
    this.alarmService
      .createSilence({
        name: raw.name.trim(),
        durationMinutes: Number(raw.durationMinutes),
        applicationId: raw.applicationId || null,
        alarmRuleId: raw.alarmRuleId || null,
        reason: raw.reason.trim() || null,
      })
      .subscribe({
        next: (created) => {
          this.isSavingSilence.set(false);
          const defaults = {
            name: '',
            durationMinutes: 60,
            applicationId: '',
            alarmRuleId: '',
            reason: '',
          };
          if (this.silenceFormDir()) {
            this.silenceFormDir()!.resetForm(defaults);
          } else {
            this.silenceForm.reset(defaults);
          }
          this.snackBar.open(`Created silence "${created.name}".`, 'Close', { duration: 2500 });
          this.loadAll();
        },
        error: (err) => {
          this.isSavingSilence.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to create silence window.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  private severityRank(severity: number | string): number {
    switch (this.formatSeverity(severity)) {
      case 'Info':
        return 0;
      case 'Warning':
        return 1;
      case 'Critical':
        return 2;
      default:
        return 3;
    }
  }

  onDeliverySortChange(sort: Sort): void {
    this.deliverySort.set(sort);
    this.deliveryPageIndex.set(0);
  }

  deleteSilence(silence: AlarmSilenceWindowDto): void {
    if (!this.alarmService.deleteSilence) return;
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Remove Silence Window',
        message: `Remove silence window "${silence.name}"? Matching alarms will resume firing notifications immediately.`,
        confirmText: 'Remove',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.alarmService.deleteSilence!(silence.id).subscribe({
        next: () => {
          this.snackBar.open('Silence window removed.', 'Close', { duration: 2200 });
          this.loadAll();
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to delete silence window.'), 'Close', {
            duration: 3000,
          });
        },
      });
    });
  }

  evaluateNow(): void {
    this.isEvaluating.set(true);
    this.alarmService.evaluateRules().subscribe({
      next: (res) => {
        this.isEvaluating.set(false);
        this.snackBar.open(
          `Evaluated ${res.rulesEvaluated.toLocaleString('en-US')} rules: ${res.incidentsTriggered.toLocaleString('en-US')} triggered, ${(res.incidentsAutoResolved ?? 0).toLocaleString('en-US')} auto-resolved.`,
          'Close',
          { duration: 3500 },
        );
        this.loadAll();
      },
      error: (err) => {
        this.isEvaluating.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to evaluate alarm rules.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  acknowledgeIncident(incident: AlarmIncidentDto): void {
    this.alarmService.acknowledgeIncident(incident.id).subscribe({
      next: () => {
        this.snackBar.open('Incident acknowledged.', 'Close', { duration: 2200 });
        this.loadAll();
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to acknowledge incident.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  resolveIncident(incident: AlarmIncidentDto): void {
    this.alarmService.resolveIncident(incident.id).subscribe({
      next: () => {
        this.snackBar.open('Incident resolved.', 'Close', { duration: 2200 });
        this.loadAll();
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to resolve incident.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  extractIncidentEndpoint(inc: AlarmIncidentDto): string | null {
    if (inc.evidenceJson) {
      try {
        const parsed: unknown = JSON.parse(inc.evidenceJson);
        if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
          const ep = firstString(parsed as Record<string, unknown>, ['endpoint', 'Endpoint']);
          if (ep) {
            return ep;
          }
        }
      } catch {
        // Fall back to deduplication key / title
      }
    }

    if (inc.deduplicationKey?.toLowerCase().startsWith('p95:')) {
      const firstColon = inc.deduplicationKey.indexOf(':');
      const secondColon = firstColon >= 0 ? inc.deduplicationKey.indexOf(':', firstColon + 1) : -1;
      if (secondColon >= 0 && secondColon + 1 < inc.deduplicationKey.length) {
        const fromKey = inc.deduplicationKey.slice(secondColon + 1).trim();
        if (fromKey) {
          return fromKey;
        }
      }
    }

    for (const prefix of ['High P95 latency on ', 'High median (P50) latency on ']) {
      if (inc.title?.toLowerCase().startsWith(prefix.toLowerCase())) {
        const fromTitle = inc.title.slice(prefix.length).trim();
        if (fromTitle) {
          return fromTitle;
        }
      }
    }

    return null;
  }

  excludeIncidentEndpoint(incident: AlarmIncidentDto): void {
    if (!this.alarmService.excludeIncidentEndpoint) return;
    this.alarmService.excludeIncidentEndpoint(incident.id).subscribe({
      next: (res) => {
        this.snackBar.open(
          `Excluded ${res.excludedEndpoint} from "${res.rule.name}" and resolved incident.`,
          'Close',
          { duration: 3500 },
        );
        this.loadAll();
      },
      error: (err) => {
        this.snackBar.open(
          apiErrorMessage(err, 'Failed to exclude endpoint from alarm rule.'),
          'Close',
          { duration: 3000 },
        );
      },
    });
  }

  isLatencyRuleType(ruleType: number | string): boolean {
    return ruleType === 4 || ruleType === 'HighP95Latency';
  }

  openCreateRuleDialog(): void {
    const ref = this.dialog.open(AlarmRuleDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
    });
    ref.afterClosed().subscribe((saved: AlarmRuleDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Saved rule "${saved.name}".`, 'Close', { duration: 2500 });
      }
    });
  }

  openEditRuleDialog(rule: AlarmRuleDto): void {
    const ref = this.dialog.open(AlarmRuleDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: { rule },
    });
    ref.afterClosed().subscribe((saved: AlarmRuleDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Updated rule "${saved.name}".`, 'Close', { duration: 2500 });
      }
    });
  }

  deleteRule(rule: AlarmRuleDto): void {
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: `Delete alarm rule "${rule.name}"?`,
        message: 'Removes this alarm rule and any associated historical incidents.',
        confirmText: 'Delete Rule',
        isDestructive: true,
      },
    });
    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.alarmService.deleteRule(rule.id).subscribe({
        next: () => {
          this.loadAll();
          this.snackBar.open('Alarm rule deleted.', 'Close', { duration: 2200 });
        },
      });
    });
  }

  openAddChannelDialog(): void {
    const ref = this.dialog.open(NotificationChannelDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
    });
    ref.afterClosed().subscribe((saved: NotificationChannelDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Added notification channel "${saved.name}".`, 'Close', {
          duration: 2500,
        });
      }
    });
  }

  openEditChannelDialog(channel: NotificationChannelDto): void {
    const ref = this.dialog.open(NotificationChannelDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: { channel },
    });
    ref.afterClosed().subscribe((saved: NotificationChannelDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Updated channel "${saved.name}".`, 'Close', { duration: 2500 });
      }
    });
  }

  testChannel(channel: NotificationChannelDto): void {
    this.channelService.sendTestNotification(channel.id).subscribe({
      next: (res) => {
        const outcome = res.deliveries[0]?.responseSummary ?? 'Dispatched';
        this.snackBar.open(`${channel.name}: ${outcome}`, 'Close', { duration: 3500 });
        this.loadAll();
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to send test notification.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  sendHealthDigest(): void {
    this.channelService.sendDigest(null, 24).subscribe({
      next: (res) => {
        this.snackBar.open(
          `Digest dispatched to ${res.channelsTargeted} channel(s): ${res.successCount} succeeded.`,
          'Close',
          { duration: 3500 },
        );
        this.loadAll();
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to send health digest.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  deleteChannel(channel: NotificationChannelDto): void {
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: `Delete channel "${channel.name}"?`,
        message: 'Removes this notification destination and its delivery logs.',
        confirmText: 'Delete Channel',
        isDestructive: true,
      },
    });
    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.channelService.deleteChannel(channel.id).subscribe({
        next: () => {
          this.loadAll();
          this.snackBar.open('Notification channel deleted.', 'Close', { duration: 2200 });
        },
      });
    });
  }

  isStatusOpenOrAck(status: number | string): boolean {
    return status !== 2 && status !== 'Resolved';
  }

  isTriggeredOnly(status: number | string): boolean {
    return status === 0 || status === 'Triggered';
  }
}

function firstString(obj: Record<string, unknown>, keys: readonly string[]): string | null {
  for (const key of keys) {
    const val = obj[key];
    if (typeof val === 'string' && val.trim().length > 0) {
      return val.trim();
    }
  }
  return null;
}
