import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ExceptionIssueSummaryDto,
  formatIssueStatusLabel,
} from '../../../core/models/observability.models';
import { IssueService } from '../../../core/services/issue/issue.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SourceMapDialogComponent } from '../source-map-dialog/source-map-dialog.component';

@Component({
  imports: [
    DatePipe,
    FormsModule,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
  ],
  selector: 'app-issues-page',
  templateUrl: './issues-page.component.html',
  styleUrl: './issues-page.component.scss',
})
export class IssuesPageComponent {
  private readonly issueService = inject(IssueService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatIssueStatusLabel;

  protected readonly statusFilter = signal<number | null>(0);
  protected readonly regressedOnly = signal(false);
  protected readonly searchQuery = signal('');
  protected readonly issues = signal<ExceptionIssueSummaryDto[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly isLoading = signal(true);

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      this.loadIssues(appId);
    });
  }

  loadIssues(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    this.issueService
      .searchIssues({
        applicationId: appId,
        status: this.statusFilter(),
        regressedOnly: this.regressedOnly(),
        search: this.searchQuery().trim() || null,
        page: 1,
        pageSize: 50,
      })
      .subscribe({
        next: (page) => {
          this.issues.set(page.items);
          this.totalCount.set(page.totalCount);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load issues.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  setStatus(issue: ExceptionIssueSummaryDto, status: number, event: Event): void {
    event.preventDefault();
    event.stopPropagation();

    this.issueService.updateIssueStatus(issue.id, status, issue.lastSeenVersion).subscribe({
      next: () => {
        this.snackBar.open(`Issue marked ${formatIssueStatusLabel(status)}.`, 'Close', {
          duration: 2500,
        });
        this.loadIssues();
      },
      error: (err) => {
        this.snackBar.open(apiErrorMessage(err, 'Failed to update issue status.'), 'Close', {
          duration: 3000,
        });
      },
    });
  }

  openSourceMapsDialog(): void {
    const ref = this.dialog.open(SourceMapDialogComponent, {
      width: '660px',
      data: { applicationId: this.contextService.selectedApplicationId() },
    });
    ref.afterClosed().subscribe((uploaded) => {
      if (uploaded) {
        this.loadIssues();
      }
    });
  }
}
