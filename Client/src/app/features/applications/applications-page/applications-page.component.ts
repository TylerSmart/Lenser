import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  IngestionKeyDto,
  formatEnvironmentLabel,
  formatHealthLabel,
  formatKeyTypeLabel,
  healthSignalIcon,
} from '../../../core/models/observability.models';
import { ApplicationService } from '../../../core/services/application/application.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { ApplicationDialogComponent } from '../application-dialog/application-dialog.component';
import { IngestionKeyDialogComponent } from '../ingestion-key-dialog/ingestion-key-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatChipsModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatSortModule,
    MatTableModule,
    MatTooltipModule,
  ],
  selector: 'app-applications-page',
  templateUrl: './applications-page.component.html',
  styleUrl: './applications-page.component.scss',
})
export class ApplicationsPageComponent {
  private readonly applicationService = inject(ApplicationService);
  private readonly authService = inject(AuthService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router, { optional: true });
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatEnv = formatEnvironmentLabel;
  protected readonly formatHealth = formatHealthLabel;
  protected readonly formatKeyType = formatKeyTypeLabel;
  protected readonly signalIcon = healthSignalIcon;

  protected readonly applications = signal<ApplicationDto[]>([]);
  protected readonly selectedAppId = signal<string | null>(null);
  protected readonly keys = signal<IngestionKeyDto[]>([]);
  protected readonly keysSort = signal<Sort>({ active: '', direction: '' });
  protected readonly keyColumns = [
    'name',
    'keyType',
    'keyPrefix',
    'rateLimitRps',
    'lastUsedAt',
    'actions',
  ] as const;
  protected readonly sortedKeys = computed(() => {
    const items = [...this.keys()];
    const { active, direction } = this.keysSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'name':
          return a.name.localeCompare(b.name) * factor;
        case 'keyType':
          return (
            this.formatKeyType(a.keyType).localeCompare(this.formatKeyType(b.keyType)) * factor
          );
        case 'keyPrefix':
          return a.keyPrefix.localeCompare(b.keyPrefix) * factor;
        case 'rateLimitRps':
          return (a.rateLimitRps - b.rateLimitRps) * factor;
        case 'lastUsedAt': {
          const aTime = a.lastUsedAt ? Date.parse(a.lastUsedAt) : 0;
          const bTime = b.lastUsedAt ? Date.parse(b.lastUsedAt) : 0;
          return (aTime - bTime) * factor;
        }
        default:
          return 0;
      }
    });
  });
  protected readonly isLoading = signal(true);
  protected readonly isLoadingKeys = signal(false);
  protected readonly testingAppId = signal<string | null>(null);

  protected readonly selectedApp = computed(
    () => this.applications().find((a) => a.id === this.selectedAppId()) ?? null,
  );
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  constructor() {
    this.loadApplications();
  }

  loadApplications(preferredSelectId?: string): void {
    this.isLoading.set(true);
    this.applicationService.getApplications().subscribe({
      next: (apps) => {
        this.applications.set(apps);
        this.contextService.applications.set(apps);
        this.isLoading.set(false);
        const targetId =
          preferredSelectId ??
          (apps.some((a) => a.id === this.selectedAppId()) ? this.selectedAppId() : apps[0]?.id) ??
          null;
        if (targetId) {
          this.selectApplication(targetId);
        } else {
          this.keys.set([]);
        }
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load applications.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  selectAppContext(id: string): void {
    this.contextService.setApplication?.(id);
  }

  selectApplication(id: string): void {
    this.selectedAppId.set(id);
    if (!this.isAdmin()) {
      this.keys.set([]);
      this.isLoadingKeys.set(false);
      return;
    }

    this.isLoadingKeys.set(true);
    this.applicationService.getIngestionKeys(id).subscribe({
      next: (keys) => {
        this.keys.set(keys);
        this.isLoadingKeys.set(false);
      },
      error: () => {
        this.keys.set([]);
        this.isLoadingKeys.set(false);
      },
    });
  }

  sendTestTelemetry(app: ApplicationDto, event: Event): void {
    event.stopPropagation();
    if (this.testingAppId() || !this.applicationService.sendTestTelemetry) return;

    this.testingAppId.set(app.id);
    this.applicationService.sendTestTelemetry(app.id).subscribe({
      next: (res) => {
        this.testingAppId.set(null);
        this.loadApplications(app.id);
        const snack = this.snackBar.open(
          `Sent sample trace for ${app.name} (${res.acceptedSpans.toLocaleString('en-US')} spans).`,
          'Inspect Trace',
          { duration: 5000 },
        );
        snack?.onAction?.().subscribe(() => {
          void this.router?.navigate(['/traces', res.traceId]);
        });
      },
      error: (err) => {
        this.testingAppId.set(null);
        this.snackBar.open(apiErrorMessage(err, 'Failed to send test telemetry.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  openCreateDialog(): void {
    const ref = this.dialog.open(ApplicationDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
    });
    ref.afterClosed().subscribe((created: ApplicationDto | null) => {
      if (created) {
        this.loadApplications(created.id);
        this.snackBar.open(`Registered ${created.name}.`, 'Close', { duration: 2500 });
      }
    });
  }

  openEditDialog(app: ApplicationDto): void {
    const ref = this.dialog.open(ApplicationDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: { application: app },
    });
    ref.afterClosed().subscribe((updated: ApplicationDto | null) => {
      if (updated) {
        this.loadApplications(updated.id);
        this.snackBar.open(`Updated ${updated.name}.`, 'Close', { duration: 2500 });
      }
    });
  }

  deleteApplication(app: ApplicationDto): void {
    if (app.isSystemSelfMonitor) return;

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Application',
        message: `Delete "${app.name}" and all of its stored logs, requests, traces, and keys?`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.applicationService.deleteApplication(app.id).subscribe({
        next: () => {
          this.snackBar.open(`Deleted ${app.name}.`, 'Close', { duration: 2500 });
          this.contextService.loadApplications?.();
          this.loadApplications();
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to delete application.'), 'Close', {
            duration: 3500,
          });
        },
      });
    });
  }

  openCreateKeyDialog(app: ApplicationDto): void {
    const ref = this.dialog.open(IngestionKeyDialogComponent, {
      width: '580px',
      maxWidth: '95vw',
      data: { applicationId: app.id, applicationName: app.name },
    });
    ref.afterClosed().subscribe(() => {
      this.selectApplication(app.id);
      this.loadApplications(app.id);
    });
  }

  revokeKey(app: ApplicationDto, key: IngestionKeyDto): void {
    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Revoke Ingestion Key',
        message: `Revoke "${key.name}" (${key.keyPrefix}...)? SDKs using this key will immediately stop ingesting.`,
        confirmText: 'Revoke',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.applicationService.revokeIngestionKey(app.id, key.id).subscribe({
        next: () => {
          this.snackBar.open(`Revoked key "${key.name}".`, 'Close', { duration: 2500 });
          this.selectApplication(app.id);
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to revoke key.'), 'Close', {
            duration: 3000,
          });
        },
      });
    });
  }
}
