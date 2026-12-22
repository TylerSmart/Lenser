import { A11yModule } from '@angular/cdk/a11y';
import { Component, inject, signal } from '@angular/core';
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
import { NotificationChannelDto } from '../../../core/models/observability.models';
import { NotificationChannelService } from '../../../core/services/notification-channel/notification-channel.service';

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
  selector: 'app-notification-channel-dialog',
  templateUrl: './notification-channel-dialog.component.html',
  styleUrl: './notification-channel-dialog.component.scss',
})
export class NotificationChannelDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly channelService = inject(NotificationChannelService);
  private readonly dialogRef = inject(MatDialogRef<NotificationChannelDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);
  protected readonly data = inject<{ channel?: NotificationChannelDto } | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly isSaving = signal(false);
  protected readonly form = this.fb.nonNullable.group({
    name: [this.data?.channel?.name ?? '', [Validators.required, Validators.minLength(2)]],
    channelType: [this.parseType(this.data?.channel?.channelType), [Validators.required]],
    isEnabled: [this.data?.channel?.isEnabled ?? true],
    endpointUrl: [this.data?.channel?.endpointUrl ?? ''],
    accessTokenOrKey: [''],
    recipientOrUserKey: [this.data?.channel?.recipientOrUserKey ?? ''],
    smtpHost: [this.data?.channel?.smtpHost ?? ''],
    smtpPort: [this.data?.channel?.smtpPort ?? 587],
    smtpUsername: [this.data?.channel?.smtpUsername ?? ''],
    smtpFromAddress: [this.data?.channel?.smtpFromAddress ?? ''],
    smtpUseSsl: [this.data?.channel?.smtpUseSsl ?? true],
    minSeverity: [this.parseSeverity(this.data?.channel?.minSeverity), [Validators.required]],
    enableScheduledDigest: [this.data?.channel?.enableScheduledDigest ?? true],
    digestDayOfWeek: [this.parseDay(this.data?.channel?.digestDayOfWeek)],
    digestHourUtc: [this.data?.channel?.digestHourUtc ?? 9],
  });

  submit(): void {
    if (this.form.invalid || this.isSaving()) return;
    this.isSaving.set(true);

    const raw = this.form.getRawValue();
    const payload = {
      name: raw.name.trim(),
      channelType: Number(raw.channelType),
      isEnabled: raw.isEnabled,
      endpointUrl: raw.endpointUrl.trim() || null,
      accessTokenOrKey: raw.accessTokenOrKey.trim() || null,
      recipientOrUserKey: raw.recipientOrUserKey.trim() || null,
      smtpHost: raw.smtpHost.trim() || null,
      smtpPort: Number(raw.smtpPort) || 587,
      smtpUsername: raw.smtpUsername.trim() || null,
      smtpFromAddress: raw.smtpFromAddress.trim() || null,
      smtpUseSsl: raw.smtpUseSsl,
      minSeverity: Number(raw.minSeverity),
      enableScheduledDigest: raw.enableScheduledDigest,
      digestDayOfWeek: Number(raw.digestDayOfWeek),
      digestHourUtc: Number(raw.digestHourUtc),
    };

    const obs = this.data?.channel
      ? this.channelService.updateChannel(this.data.channel.id, payload)
      : this.channelService.createChannel(payload);

    obs.subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to save notification channel.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  private parseType(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    if (val === 'SlackWebhook') return 1;
    if (val === 'Pushover') return 2;
    if (val === 'SmtpEmail') return 3;
    if (val === 'DiscordWebhook') return 4;
    return 0;
  }

  private parseSeverity(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    if (val === 'Info') return 0;
    if (val === 'Critical') return 2;
    return 1;
  }

  private parseDay(val: number | string | undefined): number {
    if (typeof val === 'number') return val;
    switch (val) {
      case 'Monday':
        return 1;
      case 'Tuesday':
        return 2;
      case 'Wednesday':
        return 3;
      case 'Thursday':
        return 4;
      case 'Friday':
        return 5;
      case 'Saturday':
        return 6;
      default:
        return 0;
    }
  }
}
