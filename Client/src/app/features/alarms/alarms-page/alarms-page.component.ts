import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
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
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { NotificationChannelService } from '../../../core/services/notification-channel/notification-channel.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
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
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTabsModule,
  ],
  selector: 'app-alarms-page',
  templateUrl: './alarms-page.component.html',
  styleUrl: './alarms-page.component.scss',
})
export class AlarmsPageComponent {
  private readonly alarmService = inject(AlarmService);
  private readonly channelService = inject(NotificationChannelService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatSeverity = formatAlarmSeverityLabel;
  protected readonly formatStatus = formatAlarmStatusLabel;
  protected readonly formatRuleType = formatAlarmRuleTypeLabel;
  protected readonly formatChannelType = formatNotificationChannelTypeLabel;

  protected readonly activeTab = signal<AlarmsTab>('incidents');
  protected readonly activeTabIndex = computed(() => {
    const t = this.activeTab();
    return t === 'rules' ? 1 : t === 'channels' ? 2 : 0;
  });
  protected readonly highlightedIncidentId = signal<string | null>(null);
  protected readonly statusFilter = signal<number | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly isEvaluating = signal(false);

  protected readonly incidents = signal<readonly AlarmIncidentDto[]>([]);
  protected readonly rules = signal<readonly AlarmRuleDto[]>([]);
  protected readonly channels = signal<readonly NotificationChannelDto[]>([]);
  protected readonly deliveryLogs = signal<readonly NotificationDeliveryLogDto[]>([]);

  constructor() {
    this.route.queryParamMap.subscribe((params) => {
      const incidentId = params.get('incidentId');
      if (incidentId) {
        this.highlightedIncidentId.set(incidentId);
        this.activeTab.set('incidents');
      }
    });

    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const status = this.statusFilter();
      this.loadAll(appId, status);
    });
  }

  setTab(tab: AlarmsTab): void {
    this.activeTab.set(tab);
  }

  onTabIndexChange(index: number): void {
    this.activeTab.set(index === 1 ? 'rules' : index === 2 ? 'channels' : 'incidents');
  }

  onStatusFilterChange(event: Event): void {
    const raw = (event.target as HTMLSelectElement).value;
    this.statusFilter.set(raw === '' ? null : Number(raw));
  }

  loadAll(appId = this.contextService.selectedApplicationId(), status = this.statusFilter()): void {
    this.isLoading.set(true);
    this.alarmService
      .searchIncidents({ applicationId: appId, status, page: 1, pageSize: 50 })
      .subscribe({
        next: (res) => {
          this.incidents.set(res.items);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load alarm incidents.'), 'Close', {
            duration: 3000,
          });
        },
      });

    this.alarmService.getRules(appId).subscribe({
      next: (rules) => this.rules.set(rules),
    });

    this.channelService.getChannels().subscribe({
      next: (channels) => this.channels.set(channels),
    });

    this.channelService.getDeliveryLogs(null, 30).subscribe({
      next: (logs) => this.deliveryLogs.set(logs),
    });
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
    const ref = this.dialog.open(AlarmRuleDialogComponent, { width: '520px' });
    ref.afterClosed().subscribe((saved: AlarmRuleDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Saved rule "${saved.name}".`, 'Close', { duration: 2500 });
      }
    });
  }

  openEditRuleDialog(rule: AlarmRuleDto): void {
    const ref = this.dialog.open(AlarmRuleDialogComponent, { width: '520px', data: { rule } });
    ref.afterClosed().subscribe((saved: AlarmRuleDto | null) => {
      if (saved) {
        this.loadAll();
        this.snackBar.open(`Updated rule "${saved.name}".`, 'Close', { duration: 2500 });
      }
    });
  }

  deleteRule(rule: AlarmRuleDto): void {
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '400px',
      data: {
        title: `Delete alarm rule "${rule.name}"?`,
        message: 'Removes this alarm rule and any associated historical incidents.',
        confirmLabel: 'Delete Rule',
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
    const ref = this.dialog.open(NotificationChannelDialogComponent, { width: '520px' });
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
      width: '400px',
      data: {
        title: `Delete channel "${channel.name}"?`,
        message: 'Removes this notification destination and its delivery logs.',
        confirmLabel: 'Delete Channel',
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
