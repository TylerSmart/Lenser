import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ExceptionIssueSummaryDto,
  formatIssueStatusLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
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
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTableModule,
  ],
  selector: 'app-issues-page',
  templateUrl: './issues-page.component.html',
  styleUrl: './issues-page.component.scss',
})
export class IssuesPageComponent {
  private readonly issueService = inject(IssueService);
  private readonly authService = inject(AuthService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatStatus = formatIssueStatusLabel;
  protected readonly displayedColumns = [
    'issue',
    'status',
    'application',
    'events',
    'lastSeenAt',
    'actions',
  ] as const;
  protected readonly pageSizeOptions = [10, 25, 50, 100];

  protected readonly statusFilter = signal<number | null>(0);
  protected readonly regressedOnly = signal(false);
  protected readonly searchQuery = signal('');
  protected readonly issues = signal<ExceptionIssueSummaryDto[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(25);
  protected readonly isLoading = signal(true);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  constructor() {
    let initialized = false;
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      const statusRaw = params.get('status');
      const regressedOnly = params.get('regressedOnly');
      const prevAppId = this.contextService.selectedApplicationId();

      if (statusRaw !== null) {
        this.statusFilter.set(statusRaw === '' || statusRaw === 'all' ? null : Number(statusRaw));
      }
      if (regressedOnly !== null) {
        this.regressedOnly.set(regressedOnly === 'true');
      }
      if (appId) {
        this.contextService.setApplication?.(appId);
      }

      if (initialized && (!appId || appId === prevAppId)) {
        this.applyFilters();
      }
      initialized = true;
    });

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      untracked(() => {
        this.pageIndex.set(0);
        this.loadIssues(appIds);
      });
    });
  }

  applyFilters(): void {
    this.pageIndex.set(0);
    this.loadIssues();
  }

  onPageChange(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
    this.loadIssues();
  }

  openIssue(issue: ExceptionIssueSummaryDto): void {
    void this.router.navigate(['/issues', issue.id]);
  }

  loadIssues(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    this.issueService
      .searchIssues({
        applicationIds: appIds,
        status: this.statusFilter(),
        regressedOnly: this.regressedOnly(),
        search: this.searchQuery().trim() || null,
        page: this.pageIndex() + 1,
        pageSize: this.pageSize(),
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
    const appIds = this.contextService.selectedApplicationIds();
    const ref = this.dialog.open(SourceMapDialogComponent, {
      width: '660px',
      maxWidth: '95vw',
      data: {
        applicationId: appIds[0] ?? null,
        applicationIds: appIds,
      },
    });
    ref.afterClosed().subscribe((uploaded) => {
      if (uploaded) {
        this.loadIssues();
      }
    });
  }
}
