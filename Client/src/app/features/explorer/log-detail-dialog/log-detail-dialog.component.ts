import { A11yModule } from '@angular/cdk/a11y';
import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import {
  LogEntryDto,
  formatLogLevelLabel,
  formatSourceRoleLabel,
} from '../../../core/models/observability.models';

export interface LogPropertyEntry {
  readonly key: string;
  readonly value: string;
}

export interface LogDetailDialogResult {
  readonly filterText?: string;
}

@Component({
  imports: [
    A11yModule,
    DatePipe,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatIconModule,
    MatTableModule,
    MatTooltipModule,
  ],
  selector: 'app-log-detail-dialog',
  templateUrl: './log-detail-dialog.component.html',
  styleUrl: './log-detail-dialog.component.scss',
})
export class LogDetailDialogComponent {
  protected readonly log = inject<LogEntryDto>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(
    MatDialogRef<LogDetailDialogComponent, LogDetailDialogResult>,
  );
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatLevel = formatLogLevelLabel;
  protected readonly formatRole = formatSourceRoleLabel;
  protected readonly propColumns = ['key', 'value'] as const;

  protected readonly formattedJson = computed<string | null>(() => {
    const raw = this.log.propertiesJson;
    if (!raw) return null;
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  });

  protected readonly parsedProperties = computed<readonly LogPropertyEntry[]>(() => {
    const raw = this.log.propertiesJson;
    if (!raw) return [];
    try {
      const parsed: unknown = JSON.parse(raw);
      if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
        return Object.entries(parsed).map(([key, value]) => ({
          key,
          value:
            typeof value === 'string'
              ? value
              : value === null || value === undefined
                ? 'null'
                : JSON.stringify(value),
        }));
      }
      return [];
    } catch {
      return [];
    }
  });

  filterByValue(value: string): void {
    this.dialogRef.close({ filterText: value });
  }

  openTrace(): void {
    if (!this.log.traceId) return;
    this.dialogRef.close();
    void this.router.navigate(['/traces', this.log.traceId]);
  }

  async copyJson(): Promise<void> {
    const payload = this.formattedJson() ?? JSON.stringify(this.log, null, 2);
    await this.copyText(payload, 'Log JSON');
  }

  async copyTraceId(): Promise<void> {
    if (!this.log.traceId) return;
    await this.copyText(this.log.traceId, 'Trace ID');
  }

  close(): void {
    this.dialogRef.close();
  }

  private async copyText(text: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2200 });
    } catch {
      this.snackBar.open('Copy failed — select text manually.', 'Close', { duration: 2500 });
    }
  }
}
