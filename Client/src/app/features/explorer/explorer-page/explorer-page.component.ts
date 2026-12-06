import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, signal, untracked } from '@angular/core';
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
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  InboundRequestSummaryDto,
  LogEntryDto,
  formatLogLevelLabel,
} from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { RequestDetailDialogComponent } from '../request-detail-dialog/request-detail-dialog.component';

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
    MatTableModule,
    MatTabsModule,
  ],
  selector: 'app-explorer-page',
  templateUrl: './explorer-page.component.html',
  styleUrl: './explorer-page.component.scss',
})
export class ExplorerPageComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatLevel = formatLogLevelLabel;
  protected readonly pageSizeOptions = [10, 25, 50, 100];
  protected readonly requestColumns = [
    'timestamp',
    'request',
    'statusCode',
    'applicationName',
    'clientIp',
    'durationMs',
    'trace',
  ] as const;
  protected readonly logColumns = [
    'timestamp',
    'level',
    'applicationName',
    'category',
    'message',
    'trace',
  ] as const;

  protected readonly activeTabIndex = signal(0);
  protected readonly searchQuery = signal('');
  protected readonly statusGroup = signal('');
  protected readonly threatOnly = signal(false);
  protected readonly minLogLevel = signal<number | null>(null);

  protected readonly requests = signal<InboundRequestSummaryDto[]>([]);
  protected readonly requestsTotal = signal(0);
  protected readonly requestsPageIndex = signal(0);
  protected readonly requestsPageSize = signal(25);

  protected readonly logs = signal<LogEntryDto[]>([]);
  protected readonly logsTotal = signal(0);
  protected readonly logsPageIndex = signal(0);
  protected readonly logsPageSize = signal(25);

  protected readonly isLoading = signal(true);
  protected readonly isLoadingLogs = signal(false);

  constructor() {
    let initialized = false;
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      const tab = params.get('tab');
      const statusGroup = params.get('statusGroup');
      const minLevelRaw = params.get('minLevel');
      const threatOnly = params.get('threatOnly');
      const prevAppId = this.contextService.selectedApplicationId();

      if (tab === 'logs') {
        this.activeTabIndex.set(1);
      } else if (tab === 'requests') {
        this.activeTabIndex.set(0);
      }

      if (statusGroup !== null) {
        this.statusGroup.set(statusGroup);
      }
      if (minLevelRaw !== null && minLevelRaw !== '' && !Number.isNaN(Number(minLevelRaw))) {
        this.minLogLevel.set(Number(minLevelRaw));
      }
      if (threatOnly !== null) {
        this.threatOnly.set(threatOnly === 'true');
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
      const range = this.contextService.selectedTimeRange();
      void range;
      untracked(() => {
        this.requestsPageIndex.set(0);
        this.logsPageIndex.set(0);
        this.loadAll(appIds);
      });
    });
  }

  applyFilters(): void {
    this.requestsPageIndex.set(0);
    this.logsPageIndex.set(0);
    this.loadAll();
  }

  onRequestsPageChange(event: PageEvent): void {
    this.requestsPageIndex.set(event.pageIndex);
    this.requestsPageSize.set(event.pageSize);
    this.loadRequests();
  }

  onLogsPageChange(event: PageEvent): void {
    this.logsPageIndex.set(event.pageIndex);
    this.logsPageSize.set(event.pageSize);
    this.loadLogs();
  }

  loadAll(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.loadRequests(appIds);
    this.loadLogs(appIds);
  }

  loadRequests(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    const { from, to } = this.contextService.getTimeWindow();

    this.telemetryService
      .searchRequests({
        applicationIds: appIds,
        from,
        to,
        statusGroup: this.statusGroup() || null,
        threatOnly: this.threatOnly(),
        search: this.searchQuery().trim() || null,
        page: this.requestsPageIndex() + 1,
        pageSize: this.requestsPageSize(),
      })
      .subscribe({
        next: (page) => {
          this.requests.set(page.items);
          this.requestsTotal.set(page.totalCount);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to query requests.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  loadLogs(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoadingLogs.set(true);
    const { from, to } = this.contextService.getTimeWindow();

    this.telemetryService
      .searchLogs({
        applicationIds: appIds,
        from,
        to,
        minLevel: this.minLogLevel(),
        search: this.searchQuery().trim() || null,
        page: this.logsPageIndex() + 1,
        pageSize: this.logsPageSize(),
      })
      .subscribe({
        next: (page) => {
          this.logs.set(page.items);
          this.logsTotal.set(page.totalCount);
          this.isLoadingLogs.set(false);
        },
        error: () => {
          this.isLoadingLogs.set(false);
          // Request call surfaces errors
        },
      });
  }

  openRequestDetail(req: InboundRequestSummaryDto): void {
    this.telemetryService.getRequestById(req.id).subscribe({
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
