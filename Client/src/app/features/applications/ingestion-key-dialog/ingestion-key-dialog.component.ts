import { A11yModule } from '@angular/cdk/a11y';
import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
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
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  CreatedIngestionKeyDto,
  TestTelemetryResultDto,
} from '../../../core/models/observability.models';
import { ApplicationService } from '../../../core/services/application/application.service';

export interface IngestionKeyDialogData {
  readonly applicationId: string;
  readonly applicationName: string;
}

type SnippetTab = 'dotnet' | 'angular' | 'sourcemaps' | 'agent';

@Component({
  imports: [
    A11yModule,
    DecimalPipe,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatButtonToggleModule,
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
  private readonly router = inject(Router, { optional: true });
  protected readonly data = inject<IngestionKeyDialogData>(MAT_DIALOG_DATA);

  protected readonly isSaving = signal(false);
  protected readonly isSendingTest = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly createdKey = signal<CreatedIngestionKeyDto | null>(null);
  protected readonly testResult = signal<TestTelemetryResultDto | null>(null);
  protected readonly activeSnippetTab = signal<SnippetTab>('dotnet');

  protected readonly form = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(120)]],
    keyType: [0],
    allowedOrigins: ['', [Validators.maxLength(1000)]],
    rateLimitRps: [200, [Validators.required, Validators.min(1), Validators.max(10000)]],
  });

  protected readonly activeSnippet = computed<string>(() => {
    const key = this.createdKey()?.plaintextKey ?? '<YOUR_KEY>';
    const origin = globalThis.location?.origin ?? 'https://lenser.local';
    switch (this.activeSnippetTab()) {
      case 'dotnet':
        return `"Lenser": {\n  "Endpoint": "${origin}",\n  "IngestionKey": "${key}"\n}`;
      case 'angular':
        return `provideLenser({\n  relayUrl: '/api/_lenser/ingest',\n  appVersion: environment.version,\n  tracePropagationTargets: ['${origin}/api']\n})`;
      case 'sourcemaps':
        return `npx @tylersmart/lenser-sourcemaps upload \\\n  --endpoint ${origin} \\\n  --key ${key} \\\n  --app-id ${this.data.applicationId} \\\n  --version 1.0.0 \\\n  --dir ./dist`;
      case 'agent':
        return `lenser-agent --endpoint ${origin} --key ${key} --host-name prod-node-01`;
    }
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

  sendTestTelemetry(): void {
    if (this.isSendingTest() || !this.applicationService.sendTestTelemetry) return;
    this.isSendingTest.set(true);
    this.applicationService
      .sendTestTelemetry(this.data.applicationId)
      .pipe(finalize(() => this.isSendingTest.set(false)))
      .subscribe({
        next: (res) => {
          this.testResult.set(res);
          this.snackBar.open('Sample telemetry trace ingested!', 'Close', { duration: 2800 });
        },
        error: (err) => {
          this.snackBar.open(apiErrorMessage(err, 'Failed to send test telemetry.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  openTestTrace(): void {
    const traceId = this.testResult()?.traceId;
    if (!traceId) return;
    this.dialogRef.close(this.createdKey());
    void this.router?.navigate(['/traces', traceId]);
  }

  async copySecret(): Promise<void> {
    const secret = this.createdKey()?.plaintextKey;
    if (!secret) return;
    await this.copyText(secret, 'Ingestion key');
  }

  async copyActiveSnippet(): Promise<void> {
    await this.copyText(this.activeSnippet(), 'Onboarding snippet');
  }

  onClose(): void {
    this.dialogRef.close(this.createdKey());
  }

  private async copyText(text: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2500 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }
}
