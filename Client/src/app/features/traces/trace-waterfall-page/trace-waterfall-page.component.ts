import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  LogEntryDto,
  TraceWaterfallDto,
  TraceWaterfallNodeDto,
  formatLogLevelLabel,
} from '../../../core/models/observability.models';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { formatTraceAiDebugBrief } from '../../../core/utils/ai-debug-brief';
import { LogDetailDialogComponent } from '../../explorer/log-detail-dialog/log-detail-dialog.component';
import { RequestDetailDialogComponent } from '../../explorer/request-detail-dialog/request-detail-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatIconModule,
    MatListModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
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
  protected readonly logScope = signal<'all' | 'span'>('all');
  protected readonly isLoading = signal(true);
  protected readonly notFound = signal(false);

  protected readonly suspectSpanIds = computed<ReadonlySet<string>>(() => {
    const ids = new Set<string>();
    for (const suspect of this.waterfall()?.nPlusOneSuspects ?? []) {
      for (const id of suspect.spanIds) {
        ids.add(id);
      }
    }
    return ids;
  });

  protected readonly exceptionSpanIds = computed<ReadonlySet<string>>(() => {
    const ids = new Set<string>();
    for (const ex of this.waterfall()?.exceptions ?? []) {
      if (ex.spanId) {
        ids.add(ex.spanId);
      }
    }
    return ids;
  });

  protected readonly parsedNodeMetadata = computed<Record<string, unknown> | null>(() => {
    const raw = this.selectedNode()?.metadataJson;
    if (!raw) return null;
    try {
      const parsed: unknown = JSON.parse(raw);
      return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
        ? (parsed as Record<string, unknown>)
        : null;
    } catch {
      return null;
    }
  });

  protected readonly formattedSql = computed<string | null>(() => {
    const node = this.selectedNode();
    if (!node || node.kind !== 'EfCoreSql') return null;
    const meta = this.parsedNodeMetadata();
    const rawSql =
      (typeof meta?.['command'] === 'string' && meta['command']) ||
      (typeof meta?.['commandText'] === 'string' && meta['commandText']) ||
      (typeof meta?.['sql'] === 'string' && meta['sql']) ||
      node.operationName;
    return formatSqlForDisplay(rawSql);
  });

  protected readonly httpUrlDetail = computed<string | null>(() => {
    const meta = this.parsedNodeMetadata();
    return typeof meta?.['url'] === 'string' ? meta['url'] : null;
  });

  protected readonly displayedLogs = computed<readonly LogEntryDto[]>(() => {
    const logs = this.waterfall()?.logs ?? [];
    if (this.logScope() === 'span') {
      const spanId = this.selectedNode()?.spanId;
      return spanId ? logs.filter((l) => l.spanId === spanId) : logs;
    }
    return logs;
  });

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

  focusSpanById(spanId: string): void {
    const match = this.waterfall()?.nodes.find((n) => n.spanId === spanId);
    if (match) {
      this.selectedNode.set(match);
    }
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

  openLogDetail(log: LogEntryDto): void {
    this.dialog.open(LogDetailDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      data: log,
    });
  }

  async copySql(): Promise<void> {
    const sql = this.formattedSql();
    if (!sql) return;
    await this.copyText(sql, 'SQL query');
  }

  async copyAiDebugBrief(): Promise<void> {
    const wf = this.waterfall();
    if (!wf) return;
    await this.copyText(formatTraceAiDebugBrief(wf), 'AI Debug Brief');
  }

  isErrorLog(level: number | string): boolean {
    const label = formatLogLevelLabel(level);
    return label === 'Error' || label === 'Critical';
  }

  isWarnLog(level: number | string): boolean {
    return formatLogLevelLabel(level) === 'Warning';
  }

  private async copyText(text: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.snackBar.open(`${label} copied to clipboard.`, 'Close', { duration: 2400 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }
}

function formatSqlForDisplay(raw: string): string {
  return raw
    .trim()
    .replace(
      /\s+(FROM|WHERE|INNER JOIN|LEFT JOIN|RIGHT JOIN|ORDER BY|GROUP BY|HAVING|SET|VALUES|LIMIT|OFFSET)\b/gi,
      '\n$1',
    )
    .replace(/\s+(AND|OR)\b/gi, '\n  $1');
}
