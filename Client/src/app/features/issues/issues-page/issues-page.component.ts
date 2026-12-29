import { DatePipe, DecimalPipe } from '@angular/common';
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
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ExceptionIssueSummaryDto,
  formatAppVersion,
  formatIssueStatusLabel,
  formatSourceRoleLabel,
} from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SourceMapDialogComponent } from '../source-map-dialog/source-map-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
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
    MatSortModule,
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
  protected readonly formatRole = formatSourceRoleLabel;
  protected readonly formatVersion = formatAppVersion;
  protected readonly baseColumns = [
    'issue',
    'status',
    'application',
    'events',
    'lastSeenAt',
    'actions',
  ] as const;
  protected readonly displayedColumns = computed(() =>
    this.canOperate() ? (['select', ...this.baseColumns] as const) : this.baseColumns,
  );
  protected readonly pageSizeOptions = [10, 25, 50, 100];

  protected readonly statusFilter = signal<number | null>(0);
  protected readonly sourceRoleFilter = signal<number | null>(null);
  protected readonly sortBy = signal<'lastSeen' | 'firstSeen' | 'occurrences'>('lastSeen');
  protected readonly regressedOnly = signal(false);
  protected readonly searchQuery = signal('');
  protected readonly issues = signal<ExceptionIssueSummaryDto[]>([]);
  protected readonly issuesSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedIssues = computed(() => {
    const items = [...this.issues()];
    const { active, direction } = this.issuesSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'issue':
          return a.title.localeCompare(b.title) * factor;
        case 'status':
          return this.formatStatus(a.status).localeCompare(this.formatStatus(b.status)) * factor;
        case 'application':
          return a.applicationName.localeCompare(b.applicationName) * factor;
        case 'events':
          return (a.occurrenceCount - b.occurrenceCount) * factor;
        case 'lastSeenAt':
          return (Date.parse(a.lastSeenAt) - Date.parse(b.lastSeenAt)) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly selectedIds = signal<ReadonlySet<string>>(new Set());
  protected readonly isBulkSaving = signal(false);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(25);
  protected readonly isLoading = signal(true);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly canOperate = computed(() => this.authService.hasRole('User', 'Admin'));

  protected readonly allVisibleSelected = computed(() => {
    const list = this.issues();
    const sel = this.selectedIds();
    return list.length > 0 && list.every((i) => sel.has(i.id));
  });

  constructor() {
    let initialized = false;
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      const statusRaw = params.get('status');
      const sourceRoleRaw = params.get('sourceRole');
      const regressedOnly = params.get('regressedOnly');
      const prevAppId = this.contextService.selectedApplicationId();

      if (statusRaw !== null) {
        this.statusFilter.set(statusRaw === '' || statusRaw === 'all' ? null : Number(statusRaw));
      }
      if (sourceRoleRaw !== null && sourceRoleRaw !== '' && !Number.isNaN(Number(sourceRoleRaw))) {
        this.sourceRoleFilter.set(Number(sourceRoleRaw));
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
      const env = this.contextService.selectedEnvironment?.() ?? null;
      void env;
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
        environment: this.contextService.selectedEnvironment?.() ?? null,
        status: this.statusFilter(),
        sourceRole: this.sourceRoleFilter(),
        sortBy: this.sortBy(),
        regressedOnly: this.regressedOnly(),
        search: this.searchQuery().trim() || null,
        page: this.pageIndex() + 1,
        pageSize: this.pageSize(),
      })
      .subscribe({
        next: (page) => {
          this.issues.set(page.items);
          this.totalCount.set(page.totalCount);
          const visibleIds = new Set(page.items.map((i) => i.id));
          this.selectedIds.update((prev) => {
            const kept = new Set<string>();
            for (const id of prev) {
              if (visibleIds.has(id)) kept.add(id);
            }
            return kept;
          });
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

  toggleSelect(issueId: string, checked: boolean): void {
    this.selectedIds.update((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(issueId);
      } else {
        next.delete(issueId);
      }
      return next;
    });
  }

  toggleSelectAll(checked: boolean): void {
    if (!checked) {
      this.selectedIds.set(new Set());
      return;
    }
    this.selectedIds.set(new Set(this.issues().map((i) => i.id)));
  }

  clearSelection(): void {
    this.selectedIds.set(new Set());
  }

  bulkUpdate(status: number): void {
    const ids = Array.from(this.selectedIds());
    if (ids.length === 0 || this.isBulkSaving() || !this.issueService.bulkUpdateStatus) {
      return;
    }
    this.isBulkSaving.set(true);
    this.issueService.bulkUpdateStatus({ issueIds: ids, status }).subscribe({
      next: (res) => {
        this.isBulkSaving.set(false);
        this.selectedIds.set(new Set());
        this.snackBar.open(
          `Updated ${res.updatedCount.toLocaleString('en-US')} ${res.updatedCount === 1 ? 'issue' : 'issues'} to ${formatIssueStatusLabel(status)}.`,
          'Close',
          { duration: 2800 },
        );
        this.loadIssues();
      },
      error: (err) => {
        this.isBulkSaving.set(false);
        this.snackBar.open(apiErrorMessage(err, 'Failed to bulk update issues.'), 'Close', {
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
