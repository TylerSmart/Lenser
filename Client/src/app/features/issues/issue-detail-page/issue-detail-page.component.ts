import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ExceptionIssueDetailDto,
  ExceptionOccurrenceDto,
  formatIssueStatusLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';

interface ParsedBreadcrumb {
  readonly timestamp?: string;
  readonly category?: string;
  readonly level?: string;
  readonly message?: string;
}

@Component({
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-issue-detail-page',
  templateUrl: './issue-detail-page.component.html',
  styleUrl: './issue-detail-page.component.scss',
})
export class IssueDetailPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly authService = inject(AuthService);
  private readonly issueService = inject(IssueService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatIssueStatusLabel;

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

  protected readonly detail = signal<ExceptionIssueDetailDto | null>(null);
  protected readonly selectedOccurrence = signal<ExceptionOccurrenceDto | null>(null);
  protected readonly showRawStack = signal(false);
  protected readonly isLoading = signal(true);
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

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

  loadIssue(id: string): void {
    this.isLoading.set(true);
    this.issueService.getIssueDetail(id).subscribe({
      next: (data) => {
        this.detail.set(data);
        this.selectedOccurrence.set(data.latestOccurrence);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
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
