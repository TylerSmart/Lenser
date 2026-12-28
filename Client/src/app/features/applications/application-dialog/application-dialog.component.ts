import { A11yModule } from '@angular/cdk/a11y';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import { ApplicationDto } from '../../../core/models/observability.models';
import { ApplicationService } from '../../../core/services/application/application.service';

export interface ApplicationDialogData {
  readonly application?: ApplicationDto;
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
  ],
  selector: 'app-application-dialog',
  templateUrl: './application-dialog.component.html',
  styleUrl: './application-dialog.component.scss',
})
export class ApplicationDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly applicationService = inject(ApplicationService);
  private readonly dialogRef = inject(MatDialogRef<ApplicationDialogComponent>);
  protected readonly data = inject<ApplicationDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly isEdit = !!this.data?.application;
  protected readonly isSystemSelfMonitor = !!this.data?.application?.isSystemSelfMonitor;
  protected readonly isSaving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    name: [
      this.data?.application?.name ?? '',
      [Validators.required, Validators.minLength(2), Validators.maxLength(120)],
    ],
    environment: [
      {
        value: normalizeEnvValue(this.data?.application?.environment),
        disabled: this.isSystemSelfMonitor,
      },
    ],
    description: [this.data?.application?.description ?? '', [Validators.maxLength(500)]],
    logRetentionDays: [
      this.data?.application?.logRetentionDays?.toString() ?? '',
      [Validators.min(1), Validators.max(3650)],
    ],
    requestRetentionDays: [
      this.data?.application?.requestRetentionDays?.toString() ?? '',
      [Validators.min(1), Validators.max(3650)],
    ],
  });

  onSubmit(): void {
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    const payload = {
      name: raw.name.trim(),
      environment: Number(raw.environment),
      description: raw.description.trim() || null,
      logRetentionDays: raw.logRetentionDays ? Number(raw.logRetentionDays) : null,
      requestRetentionDays: raw.requestRetentionDays ? Number(raw.requestRetentionDays) : null,
      issueRetentionDays: this.data?.application?.issueRetentionDays ?? null,
    };

    this.isSaving.set(true);
    this.errorMessage.set(null);

    const request$ =
      this.isEdit && this.data?.application
        ? this.applicationService.updateApplication(this.data.application.id, payload)
        : this.applicationService.createApplication(payload);

    request$.pipe(finalize(() => this.isSaving.set(false))).subscribe({
      next: (saved) => this.dialogRef.close(saved),
      error: (err) => this.errorMessage.set(apiErrorMessage(err, 'Failed to save application.')),
    });
  }

  onCancel(): void {
    this.dialogRef.close(null);
  }
}

function normalizeEnvValue(env: number | string | undefined): number {
  if (env === 1 || env === 'Staging') return 1;
  if (env === 2 || env === 'Development') return 2;
  return 0;
}
