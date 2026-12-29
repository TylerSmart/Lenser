import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  RetentionPurgeResultDto,
  StorageInspectionDto,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { RetentionService } from '../../../core/services/retention/retention.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSortModule,
    MatTableModule,
  ],
  selector: 'app-settings-page',
  templateUrl: './settings-page.component.html',
  styleUrl: './settings-page.component.scss',
})
export class SettingsPageComponent {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly retentionService = inject(RetentionService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly storageColumns = [
    'tableName',
    'category',
    'retentionPolicySummary',
    'totalRows',
    'estimatedSizeBytes',
    'expiredRows',
  ] as const;
  protected readonly overrideColumns = [
    'applicationName',
    'logRetentionDays',
    'requestRetentionDays',
    'issueRetentionDays',
  ] as const;

  protected readonly inspection = signal<StorageInspectionDto | null>(null);
  protected readonly lastPurgeResult = signal<RetentionPurgeResultDto | null>(null);
  protected readonly tablesSort = signal<Sort>({ active: '', direction: '' });
  protected readonly overridesSort = signal<Sort>({ active: '', direction: '' });
  protected readonly isLoading = signal(true);
  protected readonly isSaving = signal(false);
  protected readonly isPurging = signal(false);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));

  protected readonly sortedTables = computed(() => {
    const items = [...(this.inspection()?.tables ?? [])];
    const { active, direction } = this.tablesSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'tableName':
          return a.tableName.localeCompare(b.tableName) * factor;
        case 'category':
          return a.category.localeCompare(b.category) * factor;
        case 'retentionPolicySummary':
          return a.retentionPolicySummary.localeCompare(b.retentionPolicySummary) * factor;
        case 'totalRows':
          return (a.totalRows - b.totalRows) * factor;
        case 'estimatedSizeBytes':
          return ((a.estimatedSizeBytes ?? -1) - (b.estimatedSizeBytes ?? -1)) * factor;
        case 'expiredRows':
          return (a.expiredRows - b.expiredRows) * factor;
        default:
          return 0;
      }
    });
  });

  protected readonly sortedOverrides = computed(() => {
    const items = [...(this.inspection()?.applicationOverrides ?? [])];
    const { active, direction } = this.overridesSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'applicationName':
          return a.applicationName.localeCompare(b.applicationName) * factor;
        case 'logRetentionDays':
          return ((a.logRetentionDays ?? -1) - (b.logRetentionDays ?? -1)) * factor;
        case 'requestRetentionDays':
          return ((a.requestRetentionDays ?? -1) - (b.requestRetentionDays ?? -1)) * factor;
        case 'issueRetentionDays':
          return ((a.issueRetentionDays ?? -1) - (b.issueRetentionDays ?? -1)) * factor;
        default:
          return 0;
      }
    });
  });

  protected readonly form = this.fb.nonNullable.group({
    logRetentionDays: [14, [Validators.required, Validators.min(1), Validators.max(3650)]],
    requestRetentionDays: [30, [Validators.required, Validators.min(1), Validators.max(3650)]],
    issueRetentionDays: [90, [Validators.required, Validators.min(1), Validators.max(3650)]],
  });

  constructor() {
    effect(() => {
      if (this.isAdmin()) {
        this.form.enable({ emitEvent: false });
      } else {
        this.form.disable({ emitEvent: false });
      }
    });
    this.loadInspection();
  }

  formatBytes(bytes: number | null | undefined): string {
    if (bytes === null || bytes === undefined) return '—';
    if (bytes < 1024) return `${bytes.toLocaleString('en-US', { maximumFractionDigits: 0 })} B`;
    if (bytes < 1024 * 1024) {
      return `${(bytes / 1024).toLocaleString('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} KB`;
    }
    if (bytes < 1024 * 1024 * 1024) {
      return `${(bytes / (1024 * 1024)).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} MB`;
    }
    return `${(bytes / (1024 * 1024 * 1024)).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} GB`;
  }

  loadInspection(): void {
    this.isLoading.set(true);
    this.retentionService.getStorageInspection().subscribe({
      next: (data) => {
        this.inspection.set(data);
        this.form.patchValue({
          logRetentionDays: data.globalSettings.logRetentionDays,
          requestRetentionDays: data.globalSettings.requestRetentionDays,
          issueRetentionDays: data.globalSettings.issueRetentionDays,
        });
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to load storage inspection.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  savePolicy(): void {
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    this.isSaving.set(true);
    this.retentionService
      .updateGlobalSettings({
        logRetentionDays: Number(raw.logRetentionDays),
        requestRetentionDays: Number(raw.requestRetentionDays),
        issueRetentionDays: Number(raw.issueRetentionDays),
      })
      .pipe(finalize(() => this.isSaving.set(false)))
      .subscribe({
        next: () => {
          this.snackBar.open('Retention policy saved.', 'Close', { duration: 2500 });
          this.loadInspection();
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to save retention policy.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  purgeExpiredNow(): void {
    if (this.isPurging()) return;

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: {
        title: 'Purge Expired Telemetry',
        message:
          'Permanently delete all expired logs, inbound requests, trace spans, and orphaned source maps matching the retention policy?',
        confirmText: 'Purge',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed || this.isPurging()) return;
      this.isPurging.set(true);
      this.retentionService
        .purgeExpired()
        .pipe(finalize(() => this.isPurging.set(false)))
        .subscribe({
          next: (result) => {
            this.lastPurgeResult.set(result);
            const msg = result.hasMoreExpired
              ? `Purged ${result.totalDeleted.toLocaleString('en-US')} expired rows so far — continuing in background.`
              : `Purged ${result.totalDeleted.toLocaleString('en-US')} expired rows.`;
            this.snackBar.open(msg, 'Close', {
              duration: 3500,
            });
            this.loadInspection();
          },
          error: (err) => {
            this.snackBar.open(
              apiErrorMessage(err, 'Failed to purge expired telemetry.'),
              'Close',
              {
                duration: 3000,
              },
            );
          },
        });
    });
  }
}
