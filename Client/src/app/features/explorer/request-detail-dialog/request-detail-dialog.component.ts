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
import { MatIconModule } from '@angular/material/icon';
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
    MatIconModule,
  ],
  selector: 'app-request-detail-dialog',
  templateUrl: './request-detail-dialog.component.html',
  styleUrl: './request-detail-dialog.component.scss',
})
export class RequestDetailDialogComponent {
  protected readonly detail = inject<InboundRequestDetailDto>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<RequestDetailDialogComponent>);
  private readonly router = inject(Router);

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
}

function prettyJson(raw: string | null): string | null {
  if (!raw) return null;
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}
