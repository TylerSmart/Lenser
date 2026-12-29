import { A11yModule } from '@angular/cdk/a11y';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatIconModule } from '@angular/material/icon';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { InboundRequestDetailDto } from '../../../core/models/observability.models';

@Component({
  imports: [
    A11yModule,
    DatePipe,
    DecimalPipe,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatExpansionModule,
    MatIconModule,
    MatTooltipModule,
  ],
  selector: 'app-request-detail-dialog',
  templateUrl: './request-detail-dialog.component.html',
  styleUrl: './request-detail-dialog.component.scss',
})
export class RequestDetailDialogComponent {
  protected readonly detail = inject<InboundRequestDetailDto>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<RequestDetailDialogComponent>);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formattedRequestHeaders = computed(() =>
    prettyJson(this.detail.requestHeadersJson),
  );
  protected readonly formattedResponseHeaders = computed(() =>
    prettyJson(this.detail.responseHeadersJson),
  );
  protected readonly formattedRequestBody = computed(() => prettyJson(this.detail.requestBody));
  protected readonly formattedResponseBody = computed(() => prettyJson(this.detail.responseBody));

  viewWaterfall(): void {
    this.dialogRef.close();
    void this.router.navigate(['/traces', this.detail.traceId]);
  }

  close(): void {
    this.dialogRef.close();
  }

  async copyValue(value: string | null | undefined, label: string): Promise<void> {
    if (!value) return;
    try {
      await navigator.clipboard.writeText(value);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2200 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }

  async copyCurl(): Promise<void> {
    const fullPath = `${this.detail.path}${this.detail.queryString ?? ''}`;
    const lines = [`curl -X ${this.detail.method} '${fullPath}'`];
    if (this.detail.requestBody) {
      lines.push(`  -H 'Content-Type: application/json'`);
      lines.push(`  --data-raw '${this.detail.requestBody.replace(/'/g, "'\\''")}'`);
    }
    await this.copyValue(lines.join(' \\\n'), 'cURL snippet');
  }
}

function prettyJson(raw: string | null): string | null {
  if (!raw) return null;
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}
