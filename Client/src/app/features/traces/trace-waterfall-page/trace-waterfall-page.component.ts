import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  TraceWaterfallDto,
  TraceWaterfallNodeDto,
  formatLogLevelLabel,
} from '../../../core/models/observability.models';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { RequestDetailDialogComponent } from '../../explorer/request-detail-dialog/request-detail-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-trace-waterfall-page',
  templateUrl: './trace-waterfall-page.component.html',
  styleUrl: './trace-waterfall-page.component.scss',
})
export class TraceWaterfallPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly telemetryService = inject(TelemetryService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatLevel = formatLogLevelLabel;

  protected readonly waterfall = signal<TraceWaterfallDto | null>(null);
  protected readonly selectedNode = signal<TraceWaterfallNodeDto | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly notFound = signal(false);

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const traceId = params.get('traceId');
      if (traceId) {
        this.loadWaterfall(traceId);
      }
    });
  }

  loadWaterfall(traceId: string): void {
    this.isLoading.set(true);
    this.notFound.set(false);
    this.telemetryService.getTraceWaterfall(traceId).subscribe({
      next: (data) => {
        this.waterfall.set(data);
        this.selectedNode.set(data.nodes[0] ?? null);
        this.isLoading.set(false);
      },
      error: () => {
        this.notFound.set(true);
        this.isLoading.set(false);
      },
    });
  }

  barLeftPercent(node: TraceWaterfallNodeDto): number {
    const total = this.waterfall()?.totalDurationMs ?? 0;
    if (total <= 0) return 0;
    return Math.min(98, Math.max(0, (node.startOffsetMs / total) * 100));
  }

  barWidthPercent(node: TraceWaterfallNodeDto): number {
    const total = this.waterfall()?.totalDurationMs ?? 0;
    if (total <= 0) return 100;
    const raw = (node.durationMs / total) * 100;
    return Math.min(100 - this.barLeftPercent(node), Math.max(2, raw));
  }

  selectNode(node: TraceWaterfallNodeDto): void {
    this.selectedNode.set(node);
  }

  openInboundRequest(requestId: string): void {
    this.telemetryService.getRequestById(requestId).subscribe({
      next: (detail) => {
        this.dialog.open(RequestDetailDialogComponent, {
          width: '720px',
          maxWidth: '95vw',
          data: detail,
        });
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to load request details.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }
}
