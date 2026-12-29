import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ExceptionIssueDetailDto,
  ExceptionOccurrenceDto,
  ResolvedStackFrameDto,
  formatAppVersion,
  formatIssueStatusLabel,
  formatSourceRoleLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { formatIssueAiDebugBrief } from '../../../core/utils/ai-debug-brief';
import {
  TelemetryChartComponent,
  TelemetryChartDataset,
} from '../../../shared/components/telemetry-chart/telemetry-chart.component';
import { RequestDetailDialogComponent } from '../../explorer/request-detail-dialog/request-detail-dialog.component';

interface ParsedBreadcrumb {
  readonly timestamp?: string;
  readonly category?: string;
  readonly level?: string;
  readonly message?: string;
}

interface ParsedInnerException {
  readonly exceptionType?: string;
  readonly type?: string;
  readonly message?: string;
  readonly stackTrace?: string;
}

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatIconModule,
    MatProgressSpinnerModule,
    TelemetryChartComponent,
  ],
  selector: 'app-issue-detail-page',
  templateUrl: './issue-detail-page.component.html',
  styleUrl: './issue-detail-page.component.scss',
})
export class IssueDetailPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly authService = inject(AuthService);
  private readonly issueService = inject(IssueService);
  private readonly telemetryService = inject(TelemetryService, { optional: true });
  private readonly dialog = inject(MatDialog, { optional: true });
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatIssueStatusLabel;
  protected readonly formatRole = formatSourceRoleLabel;
  protected readonly formatVersion = formatAppVersion;

  protected readonly detail = signal<ExceptionIssueDetailDto | null>(null);
  protected readonly selectedOccurrenceIndex = signal(0);
  protected readonly showRawStack = signal(false);
  protected readonly inAppOnly = signal(false);
  protected readonly isLoading = signal(true);
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  protected readonly occurrences = computed<readonly ExceptionOccurrenceDto[]>(() => {
    const data = this.detail();
    if (!data) return [];
    if (data.recentOccurrences.length > 0) return data.recentOccurrences;
    return data.latestOccurrence ? [data.latestOccurrence] : [];
  });

  protected readonly selectedOccurrence = computed<ExceptionOccurrenceDto | null>(() => {
    const list = this.occurrences();
    if (list.length === 0) return null;
    const idx = Math.min(Math.max(0, this.selectedOccurrenceIndex()), list.length - 1);
    return list[idx] ?? null;
  });

  protected readonly displayedFrames = computed<readonly ResolvedStackFrameDto[]>(() => {
    const frames = this.selectedOccurrence()?.frames ?? [];
    return this.inAppOnly() ? frames.filter((f) => f.isInApp) : frames;
  });

  protected readonly innerExceptions = computed<readonly ParsedInnerException[]>(() => {
    const raw = this.selectedOccurrence()?.innerExceptionsJson;
    if (!raw) return [];
    try {
      const parsed: unknown = JSON.parse(raw);
      if (Array.isArray(parsed)) {
        return parsed;
      }
      if (parsed && typeof parsed === 'object') {
        return [parsed as ParsedInnerException];
      }
      return [];
    } catch {
      return [];
    }
  });

  protected readonly occurrenceChartLabels = computed<readonly string[]>(() => {
    const buckets = this.detail()?.occurrenceHistory ?? [];
    return buckets.map((b) =>
      new Date(b.bucketStart).toLocaleTimeString(undefined, {
        hour: 'numeric',
        minute: '2-digit',
      }),
    );
  });

  protected readonly occurrenceChartDatasets = computed<readonly TelemetryChartDataset[]>(() => {
    const buckets = this.detail()?.occurrenceHistory ?? [];
    return [
      {
        label: 'Occurrences',
        data: buckets.map((b) => b.count),
        colorRole: 'error',
        unit: ' events',
      },
    ];
  });

  protected readonly breadcrumbs = computed<ParsedBreadcrumb[]>(() => {
    const raw = this.selectedOccurrence()?.breadcrumbsJson;
    if (!raw) return [];
    try {
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  });

  constructor() {
    this.route.paramMap.subscribe((params) => {
      const id = params.get('id');
      if (id) {
        this.loadIssue(id);
      }
    });
  }

  protected formatFrameLocation(frame: {
    filePath?: string | null;
    lineNumber?: number | null;
    columnNumber?: number | null;
  }): string {
    if (!frame.filePath) return '';
    if (!frame.lineNumber) return frame.filePath;
    return frame.columnNumber
      ? `${frame.filePath}:${frame.lineNumber}:${frame.columnNumber}`
      : `${frame.filePath}:${frame.lineNumber}`;
  }

  loadIssue(id: string): void {
    this.isLoading.set(true);
    this.issueService.getIssueDetail(id).subscribe({
      next: (data) => {
        this.detail.set(data);
        this.selectedOccurrenceIndex.set(0);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  prevOccurrence(): void {
    const curr = this.selectedOccurrenceIndex();
    if (curr > 0) {
      this.selectedOccurrenceIndex.set(curr - 1);
    }
  }

  nextOccurrence(): void {
    const curr = this.selectedOccurrenceIndex();
    if (curr + 1 < this.occurrences().length) {
      this.selectedOccurrenceIndex.set(curr + 1);
    }
  }

  inspectInboundRequest(requestId: string): void {
    if (!this.telemetryService || !this.dialog) return;
    this.telemetryService.getRequestById(requestId).subscribe({
      next: (reqDetail) => {
        this.dialog?.open(RequestDetailDialogComponent, {
          width: '720px',
          maxWidth: '95vw',
          data: reqDetail,
        });
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to load HTTP request.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  async copyAiDebugBrief(): Promise<void> {
    const current = this.detail();
    if (!current) return;
    const md = formatIssueAiDebugBrief(current, this.selectedOccurrenceIndex());
    try {
      await navigator.clipboard.writeText(md);
      this.snackBar.open('AI Debug Brief copied to clipboard.', 'Close', { duration: 2400 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }

  updateStatus(status: number): void {
    const current = this.detail()?.issue;
    if (!current) return;

    this.issueService.updateIssueStatus(current.id, status, current.lastSeenVersion).subscribe({
      next: () => {
        this.snackBar.open(`Issue marked ${formatIssueStatusLabel(status)}.`, 'Close', {
          duration: 2500,
        });
        this.loadIssue(current.id);
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to update status.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }
}
