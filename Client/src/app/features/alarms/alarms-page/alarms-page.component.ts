import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  AlarmIncidentDto,
  AlarmRuleDto,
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

type AlarmsTab = 'incidents' | 'rules' | 'channels';

@Component({
  imports: [
    DatePipe,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTableModule,
    MatTabsModule,
  ],
  selector: 'app-alarms-page',
  templateUrl: './alarms-page.component.html',
  styleUrl: './alarms-page.component.scss',
})
export class AlarmsPageComponent {
  private readonly accountService = inject(AccountService);
  private readonly alarmService = inject(AlarmService);
  private readonly authService = inject(AuthService);
  private readonly channelService = inject(NotificationChannelService);
  private readonly contextService = inject(ObservabilityContextService);
  protected readonly pushService = inject(PushNotificationService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly enabledPushDeviceCount = computed(
    () => this.pushService.subscriptions().filter((s) => s.isEnabled).length,
  );

  protected readonly formatSeverity = formatAlarmSeverityLabel;
  protected readonly formatStatus = formatAlarmStatusLabel;
  protected readonly formatRuleType = formatAlarmRuleTypeLabel;
  protected readonly formatChannelType = formatNotificationChannelTypeLabel;

  protected readonly pageSizeOptions = [10, 25, 50, 100];
  protected readonly incidentColumns = [
    'severity',
    'incident',
    'scope',
    'status',
    'triggeredAt',
    'actions',
  ] as const;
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
    return t === 'rules' ? 1 : t === 'channels' ? 2 : 0;
  });
  protected readonly highlightedIncidentId = signal<string | null>(null);
  protected readonly statusFilter = signal<number | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly isEvaluating = signal(false);

  protected readonly incidents = signal<readonly AlarmIncidentDto[]>([]);
  protected readonly incidentsTotal = signal(0);
  protected readonly incidentsPageIndex = signal(0);
  protected readonly incidentsPageSize = signal(25);

  protected readonly rules = signal<readonly AlarmRuleDto[]>([]);
  protected readonly channels = signal<readonly NotificationChannelDto[]>([]);

  protected readonly deliveryLogs = signal<readonly NotificationDeliveryLogDto[]>([]);
  protected readonly deliveryPageIndex = signal(0);
  protected readonly deliveryPageSize = signal(10);
  protected readonly pagedDeliveryLogs = computed(() => {
    const start = this.deliveryPageIndex() * this.deliveryPageSize();
    return this.deliveryLogs().slice(start, start + this.deliveryPageSize());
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
      } else if (tab === 'incidents' || tab === 'rules' || tab === 'channels') {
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
    this.activeTab.set(index === 1 ? 'rules' : index === 2 ? 'channels' : 'incidents');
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

  evaluateNow(): void {
    this.isEvaluating.set(true);
    this.alarmService.evaluateRules().subscribe({
      next: (res) => {
        this.isEvaluating.set(false);
        this.snackBar.open(
          `Evaluated ${res.rulesEvaluated} rules: ${res.incidentsTriggered} triggered, ${res.notificationsDispatched} notified.`,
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
