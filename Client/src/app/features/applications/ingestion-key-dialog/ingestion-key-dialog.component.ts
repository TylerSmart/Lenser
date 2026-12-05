import { Component, computed, inject, signal } from '@angular/core';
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
import { MatSnackBar } from '@angular/material/snack-bar';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import { CreatedIngestionKeyDto } from '../../../core/models/observability.models';
import { ApplicationService } from '../../../core/services/application/application.service';

export interface IngestionKeyDialogData {
  readonly applicationId: string;
  readonly applicationName: string;
}

@Component({
  imports: [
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
  selector: 'app-ingestion-key-dialog',
  templateUrl: './ingestion-key-dialog.component.html',
  styleUrl: './ingestion-key-dialog.component.scss',
})
export class IngestionKeyDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly applicationService = inject(ApplicationService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<IngestionKeyDialogComponent>);
  protected readonly data = inject<IngestionKeyDialogData>(MAT_DIALOG_DATA);

  protected readonly isSaving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly createdKey = signal<CreatedIngestionKeyDto | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(120)]],
    keyType: [0],
    allowedOrigins: ['', [Validators.maxLength(1000)]],
    rateLimitRps: [200, [Validators.required, Validators.min(1), Validators.max(10000)]],
  });

  protected readonly dotnetSnippet = computed(() => {
    const key = this.createdKey()?.plaintextKey ?? '<YOUR_KEY>';
    return `"Lenser": {\n  "Endpoint": "${globalThis.location?.origin ?? 'https://lenser.local'}",\n  "IngestionKey": "${key}"\n}`;
  });

  onSubmit(): void {
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    this.isSaving.set(true);
    this.errorMessage.set(null);

    this.applicationService
      .createIngestionKey(this.data.applicationId, {
        name: raw.name.trim(),
        keyType: Number(raw.keyType),
        allowedOrigins: raw.allowedOrigins.trim() || null,
        rateLimitRps: Number(raw.rateLimitRps),
      })
      .pipe(finalize(() => this.isSaving.set(false)))
      .subscribe({
        next: (created) => this.createdKey.set(created),
        error: (err) => this.errorMessage.set(apiErrorMessage(err, 'Failed to create key.')),
      });
  }

  async copySecret(): Promise<void> {
    const secret = this.createdKey()?.plaintextKey;
    if (!secret) return;
    try {
      await navigator.clipboard.writeText(secret);
      this.snackBar.open('Ingestion key copied to clipboard.', 'Close', { duration: 2500 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }

  onClose(): void {
    this.dialogRef.close(this.createdKey());
  }
}
