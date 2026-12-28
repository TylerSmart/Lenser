import { A11yModule } from '@angular/cdk/a11y';
import { Component, computed, inject, signal } from '@angular/core';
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
import { AlarmRuleDto } from '../../../core/models/observability.models';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';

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
  selector: 'app-alarm-rule-dialog',
  templateUrl: './alarm-rule-dialog.component.html',
  styleUrl: './alarm-rule-dialog.component.scss',
})
export class AlarmRuleDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly alarmService = inject(AlarmService);
  protected readonly contextService = inject(ObservabilityContextService);
  private readonly dialogRef = inject(MatDialogRef<AlarmRuleDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);
  protected readonly data = inject<{ rule?: AlarmRuleDto } | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly isSaving = signal(false);
  protected readonly form = this.fb.nonNullable.group({
    name: [this.data?.rule?.name ?? '', [Validators.required, Validators.minLength(2)]],
    ruleType: [this.parseRuleType(this.data?.rule?.ruleType), [Validators.required]],
    severity: [this.parseSeverity(this.data?.rule?.severity), [Validators.required]],
    thresholdValue: [
      this.data?.rule?.thresholdValue ?? 5,
      [Validators.required, Validators.min(0.1)],
    ],
    windowMinutes: [this.data?.rule?.windowMinutes ?? 5, [Validators.required, Validators.min(1)]],
    cooldownMinutes: [
      this.data?.rule?.cooldownMinutes ?? 15,
      [Validators.required, Validators.min(1)],
    ],
    applicationId: [this.data?.rule?.applicationId ?? ''],
    isEnabled: [this.data?.rule?.isEnabled ?? true],
    autoResolve: [this.data?.rule?.autoResolve ?? true],
    autoResolveConsecutiveHealthyChecks: [
      this.data?.rule?.autoResolveConsecutiveHealthyChecks ?? 2,
      [Validators.required, Validators.min(1), Validators.max(30)],
    ],
    minSampleCount: [
      this.data?.rule?.minSampleCount ??
        (this.parseRuleType(this.data?.rule?.ruleType) === 4 ? 5 : 1),
      [Validators.required, Validators.min(1), Validators.max(10000)],
    ],
    useMedianLatency: [this.data?.rule?.useMedianLatency ?? false],
    targetPathPattern: [this.data?.rule?.targetPathPattern ?? ''],
    excludedPathPatterns: [this.data?.rule?.excludedPathPatterns ?? ''],
  });

  private readonly selectedRuleType = toSignal(this.form.controls.ruleType.valueChanges, {
    initialValue: this.form.controls.ruleType.value,
  });

  protected readonly isLatencyRule = computed<boolean>(() => Number(this.selectedRuleType()) === 4);

  protected readonly supportsPathFilters = computed<boolean>(() =>
    [0, 1, 2, 4].includes(Number(this.selectedRuleType())),
  );

  constructor() {
    this.form.controls.ruleType.valueChanges.subscribe((rt) => {
      if (!this.data?.rule && !this.form.controls.minSampleCount.dirty) {
        this.form.controls.minSampleCount.setValue(Number(rt) === 4 ? 5 : 1);
      }
    });
  }

  protected readonly thresholdHint = computed<string>(() => {
    switch (Number(this.selectedRuleType())) {
      case 0:
      case 1:
      case 2:
        return 'Count of matching events in window';
      case 3:
        return 'Trigger when >= N new or regressed exceptions occur';
      case 4:
        return 'Latency threshold in milliseconds (ms)';
      case 5:
        return 'Sustained average CPU / RAM / VRAM / Disk percentage (%)';
      case 6:
        return 'Minutes without heartbeat before offline alert';
      case 7:
        return 'Sustained GPU temperature threshold in °C';
      case 8:
        return 'Consecutive failed synthetic checks before alert';
      case 9:
        return 'Minimum TLS certificate days remaining';
      default:
        return 'Numeric threshold value';
    }
  });

  submit(): void {
    if (this.form.invalid || this.isSaving()) return;
    this.isSaving.set(true);

    const raw = this.form.getRawValue();
    const payload = {
      name: raw.name.trim(),
      ruleType: Number(raw.ruleType),
      severity: Number(raw.severity),
      thresholdValue: Number(raw.thresholdValue),
      windowMinutes: Number(raw.windowMinutes),
      cooldownMinutes: Number(raw.cooldownMinutes),
      applicationId: raw.applicationId || null,
      isEnabled: raw.isEnabled,
      autoResolve: raw.autoResolve,
      autoResolveConsecutiveHealthyChecks: Number(raw.autoResolveConsecutiveHealthyChecks),
      minSampleCount: Number(raw.minSampleCount),
      useMedianLatency: Boolean(raw.useMedianLatency),
      targetPathPattern: raw.targetPathPattern.trim() || null,
      excludedPathPatterns: raw.excludedPathPatterns.trim() || null,
    };

    const obs = this.data?.rule
      ? this.alarmService.updateRule(this.data.rule.id, payload)
      : this.alarmService.createRule(payload);

    obs.subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to save alarm rule.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  private parseRuleType(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    switch (val) {
      case 'AuthBruteForce':
        return 1;
      case 'Http5xxSpike':
        return 2;
      case 'NewOrRegressedException':
        return 3;
      case 'HighP95Latency':
        return 4;
      case 'ResourceSaturation':
        return 5;
      case 'HeartbeatMissing':
        return 6;
      case 'GpuThermalThreshold':
        return 7;
      case 'SyntheticMonitorDown':
        return 8;
      case 'SslCertificateExpiring':
        return 9;
      default:
        return 0;
    }
  }

  private parseSeverity(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    if (val === 'Info') return 0;
    if (val === 'Critical') return 2;
    return 1;
  }
}
