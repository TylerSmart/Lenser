import { A11yModule } from '@angular/cdk/a11y';
import { Component, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { apiErrorMessage } from '../../../core/api/api-error';
import { SyntheticMonitorSummaryDto } from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
  ],
  selector: 'app-monitor-dialog',
  templateUrl: './monitor-dialog.component.html',
  styleUrl: './monitor-dialog.component.scss',
})
export class MonitorDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly syntheticsService = inject(SyntheticsService);
  protected readonly contextService = inject(ObservabilityContextService);
  private readonly dialogRef = inject(MatDialogRef<MonitorDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);
  protected readonly data = inject<{ monitor?: SyntheticMonitorSummaryDto } | null>(
    MAT_DIALOG_DATA,
    { optional: true },
  );

  protected readonly isSaving = signal(false);
  protected readonly form = this.fb.nonNullable.group({
    name: [this.data?.monitor?.name ?? '', [Validators.required, Validators.minLength(2)]],
    monitorType: [this.parseMonitorType(this.data?.monitor?.monitorType), [Validators.required]],
    targetUrlOrHost: [
      this.data?.monitor?.targetUrlOrHost ?? '',
      [Validators.required, Validators.maxLength(1000)],
    ],
    expectedStatusCode: [
      this.data?.monitor?.expectedStatusCode ?? 200,
      [Validators.required, Validators.min(100), Validators.max(599)],
    ],
    expectedBodySubstring: [
      this.data?.monitor?.expectedBodySubstring ?? '',
      [Validators.maxLength(500)],
    ],
    intervalSeconds: [
      this.data?.monitor?.intervalSeconds ?? 60,
      [Validators.required, Validators.min(15), Validators.max(86400)],
    ],
    timeoutSeconds: [
      this.data?.monitor?.timeoutSeconds ?? 10,
      [Validators.required, Validators.min(1), Validators.max(120)],
    ],
    sslWarningDays: [
      this.data?.monitor?.sslWarningDays ?? 14,
      [Validators.min(1), Validators.max(365)],
    ],
    applicationId: [this.data?.monitor?.applicationId ?? ''],
    isEnabled: [this.data?.monitor?.isEnabled ?? true],
  });

  protected readonly monitorTypeSignal = toSignal(this.form.controls.monitorType.valueChanges, {
    initialValue: this.form.controls.monitorType.value,
  });

  constructor() {
    effect(() => {
      const isTcp = Number(this.monitorTypeSignal()) === 1;
      if (isTcp) {
        this.form.controls.expectedStatusCode.disable({ emitEvent: false });
        this.form.controls.expectedBodySubstring.disable({ emitEvent: false });
        this.form.controls.sslWarningDays.disable({ emitEvent: false });
      } else {
        this.form.controls.expectedStatusCode.enable({ emitEvent: false });
        this.form.controls.expectedBodySubstring.enable({ emitEvent: false });
        this.form.controls.sslWarningDays.enable({ emitEvent: false });
      }
    });
  }

  submit(): void {
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSaving.set(true);
    const raw = this.form.getRawValue();
    const isTcp = Number(raw.monitorType) === 1;
    const payload = {
      name: raw.name.trim(),
      monitorType: Number(raw.monitorType),
      targetUrlOrHost: raw.targetUrlOrHost.trim(),
      expectedStatusCode: isTcp ? 200 : Number(raw.expectedStatusCode),
      expectedBodySubstring: isTcp ? null : raw.expectedBodySubstring.trim() || null,
      intervalSeconds: Number(raw.intervalSeconds),
      timeoutSeconds: Number(raw.timeoutSeconds),
      sslWarningDays: isTcp ? null : Number(raw.sslWarningDays || 14),
      applicationId: raw.applicationId || null,
      isEnabled: raw.isEnabled,
    };

    const obs = this.data?.monitor
      ? this.syntheticsService.updateMonitor(this.data.monitor.id, payload)
      : this.syntheticsService.createMonitor(payload);

    obs.subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to save monitor.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  private parseMonitorType(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    if (val === 'Tcp') return 1;
    return 0;
  }
}
