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
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { of } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  EndpointPerformanceDto,
  InboundRequestSummaryDto,
  LogEntryDto,
  formatLogLevelLabel,
  formatSourceRoleLabel,
} from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import {
  LogDetailDialogComponent,
  LogDetailDialogResult,
} from '../log-detail-dialog/log-detail-dialog.component';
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
    MatSortModule,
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
  protected readonly formatRole = formatSourceRoleLabel;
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
    'sourceRole',
    'applicationName',
    'category',
    'message',
    'trace',
  ] as const;
  protected readonly endpointColumns = [
    'endpoint',
    'applicationName',
    'requestCount',
    'errorRate',
    'latency',
    'sqlPerReq',
    'actions',
  ] as const;

  protected readonly activeTabIndex = signal(0);
  protected readonly searchQuery = signal('');
  protected readonly statusGroup = signal('');
  protected readonly methodFilter = signal('');
  protected readonly clientIpFilter = signal('');
  protected readonly threatOnly = signal(false);
  protected readonly minLogLevel = signal<number | null>(null);
  protected readonly sourceRoleFilter = signal<number | null>(null);
  protected readonly endpointSortBy = signal<'impact' | 'p95' | 'errors' | 'volume'>('impact');

  protected readonly requests = signal<InboundRequestSummaryDto[]>([]);
  protected readonly requestsSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedRequests = computed(() => {
    const items = [...this.requests()];
    const { active, direction } = this.requestsSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'timestamp':
          return (Date.parse(a.timestamp) - Date.parse(b.timestamp)) * factor;
        case 'request':
          return `${a.method} ${a.path}`.localeCompare(`${b.method} ${b.path}`) * factor;
        case 'statusCode':
          return (a.statusCode - b.statusCode) * factor;
        case 'applicationName':
          return a.applicationName.localeCompare(b.applicationName) * factor;
        case 'clientIp':
          return (a.clientIp ?? '').localeCompare(b.clientIp ?? '') * factor;
        case 'durationMs':
          return (a.durationMs - b.durationMs) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly requestsTotal = signal(0);
  protected readonly requestsPageIndex = signal(0);
  protected readonly requestsPageSize = signal(25);

  protected readonly logs = signal<LogEntryDto[]>([]);
  protected readonly logsSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedLogs = computed(() => {
    const items = [...this.logs()];
    const { active, direction } = this.logsSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'timestamp':
          return (Date.parse(a.timestamp) - Date.parse(b.timestamp)) * factor;
        case 'level':
          return this.formatLevel(a.level).localeCompare(this.formatLevel(b.level)) * factor;
        case 'sourceRole':
          return (
            this.formatRole(a.sourceRole).localeCompare(this.formatRole(b.sourceRole)) * factor
          );
        case 'applicationName':
          return a.applicationName.localeCompare(b.applicationName) * factor;
        case 'category':
          return a.category.localeCompare(b.category) * factor;
        case 'message':
          return a.message.localeCompare(b.message) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly logsTotal = signal(0);
  protected readonly logsPageIndex = signal(0);
  protected readonly logsPageSize = signal(25);

  protected readonly endpoints = signal<EndpointPerformanceDto[]>([]);
  protected readonly endpointsSort = signal<Sort>({ active: '', direction: '' });
  protected readonly sortedEndpoints = computed(() => {
    const items = [...this.endpoints()];
    const { active, direction } = this.endpointsSort();
    if (!active || !direction) return items;
    const factor = direction === 'asc' ? 1 : -1;
    return items.sort((a, b) => {
      switch (active) {
        case 'endpoint':
          return `${a.method} ${a.endpoint}`.localeCompare(`${b.method} ${b.endpoint}`) * factor;
        case 'applicationName':
          return a.applicationName.localeCompare(b.applicationName) * factor;
        case 'requestCount':
          return (a.requestCount - b.requestCount) * factor;
        case 'errorRate':
          return (a.errorRatePercent - b.errorRatePercent) * factor;
        case 'latency':
          return (a.p95DurationMs - b.p95DurationMs) * factor;
        case 'sqlPerReq':
          return (a.avgSqlSpansPerReq - b.avgSqlSpansPerReq) * factor;
        default:
          return 0;
      }
    });
  });
  protected readonly endpointsTotal = signal(0);
  protected readonly endpointsPageIndex = signal(0);
  protected readonly endpointsPageSize = signal(25);

  protected readonly isLoading = signal(true);
  protected readonly isLoadingLogs = signal(false);
  protected readonly isLoadingEndpoints = signal(false);

  constructor() {
    let initialized = false;
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      const tab = params.get('tab');
      const statusGroup = params.get('statusGroup');
      const method = params.get('method');
      const clientIp = params.get('clientIp');
      const search = params.get('search');
      const minLevelRaw = params.get('minLevel');
      const sourceRoleRaw = params.get('sourceRole');
      const threatOnly = params.get('threatOnly');
      const prevAppId = this.contextService.selectedApplicationId();

      if (tab === 'logs') {
        this.activeTabIndex.set(1);
      } else if (tab === 'endpoints') {
        this.activeTabIndex.set(2);
      } else if (tab === 'requests') {
        this.activeTabIndex.set(0);
      }

      if (statusGroup !== null) {
        this.statusGroup.set(statusGroup);
      }
      if (method !== null) {
        this.methodFilter.set(method);
      }
      if (clientIp !== null) {
        this.clientIpFilter.set(clientIp);
      }
      if (search !== null) {
        this.searchQuery.set(search);
      }
      if (minLevelRaw !== null && minLevelRaw !== '' && !Number.isNaN(Number(minLevelRaw))) {
        this.minLogLevel.set(Number(minLevelRaw));
      }
      if (sourceRoleRaw !== null && sourceRoleRaw !== '' && !Number.isNaN(Number(sourceRoleRaw))) {
        this.sourceRoleFilter.set(Number(sourceRoleRaw));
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
      const env = this.contextService.selectedEnvironment?.() ?? null;
      void range;
      void env;
      untracked(() => {
        this.requestsPageIndex.set(0);
        this.logsPageIndex.set(0);
        this.endpointsPageIndex.set(0);
        this.loadAll(appIds);
      });
    });
  }

  applyFilters(): void {
    this.requestsPageIndex.set(0);
    this.logsPageIndex.set(0);
    this.endpointsPageIndex.set(0);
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

  onEndpointsPageChange(event: PageEvent): void {
    this.endpointsPageIndex.set(event.pageIndex);
    this.endpointsPageSize.set(event.pageSize);
    this.loadEndpoints();
  }

  loadAll(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.loadRequests(appIds);
    this.loadLogs(appIds);
    this.loadEndpoints(appIds);
  }

  loadRequests(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    const { from, to } = this.contextService.getTimeWindow();
    const environment = this.contextService.selectedEnvironment?.() ?? null;

    this.telemetryService
      .searchRequests({
        applicationIds: appIds,
        environment,
        from,
        to,
        statusGroup: this.statusGroup() || null,
        method: this.methodFilter() || null,
        clientIp: this.clientIpFilter().trim() || null,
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
    const environment = this.contextService.selectedEnvironment?.() ?? null;

    this.telemetryService
      .searchLogs({
        applicationIds: appIds,
        environment,
        from,
        to,
        minLevel: this.minLogLevel(),
        sourceRole: this.sourceRoleFilter(),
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
        },
      });
  }

  loadEndpoints(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    if (!this.telemetryService.getEndpointLeaderboard) {
      return;
    }
    this.isLoadingEndpoints.set(true);
    const { from, to } = this.contextService.getTimeWindow();
    const environment = this.contextService.selectedEnvironment?.() ?? null;

    (
      this.telemetryService.getEndpointLeaderboard({
        applicationIds: appIds,
        environment,
        from,
        to,
        search: this.searchQuery().trim() || null,
        sortBy: this.endpointSortBy(),
        page: this.endpointsPageIndex() + 1,
        pageSize: this.endpointsPageSize(),
      }) ??
      of({
        items: [],
        totalCount: 0,
        pageNumber: 1,
        pageSize: 25,
        totalPages: 0,
        hasPreviousPage: false,
        hasNextPage: false,
      })
    ).subscribe({
      next: (page) => {
        this.endpoints.set(page.items);
        this.endpointsTotal.set(page.totalCount);
        this.isLoadingEndpoints.set(false);
      },
      error: () => {
        this.isLoadingEndpoints.set(false);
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

  openLogDetail(log: LogEntryDto): void {
    const ref = this.dialog.open(LogDetailDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      data: log,
    });
    ref.afterClosed().subscribe((result?: LogDetailDialogResult) => {
      if (result?.filterText) {
        this.searchQuery.set(result.filterText);
        this.applyFilters();
      }
    });
  }

  inspectEndpointRequests(ep: EndpointPerformanceDto): void {
    this.searchQuery.set(ep.endpoint);
    this.methodFilter.set(ep.method);
    this.activeTabIndex.set(0);
    this.applyFilters();
  }
}
