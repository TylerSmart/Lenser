import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { TraceSummaryDto } from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';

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
    MatTableModule,
    MatTooltipModule,
  ],
  selector: 'app-traces-page',
  templateUrl: './traces-page.component.html',
  styleUrl: './traces-page.component.scss',
})
export class TracesPageComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private activeTracesSub: Subscription | null = null;

  protected readonly displayedColumns = [
    'rootOperation',
    'status',
    'applicationName',
    'spans',
    'totalDurationMs',
    'startedAt',
  ] as const;
  protected readonly pageSizeOptions = [10, 25, 50, 100];

  protected readonly searchQuery = signal('');
  protected readonly errorsOnly = signal(false);
  protected readonly minDurationMs = signal<string | number | null>('');
  protected readonly traces = signal<TraceSummaryDto[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(25);
  protected readonly isLoading = signal(true);

  constructor() {
    this.destroyRef.onDestroy(() => this.activeTracesSub?.unsubscribe());
    let initialized = false;
    this.route?.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const appId = params.get('appId');
      const errorsOnly = params.get('errorsOnly');
      const minDurationMs = params.get('minDurationMs');
      const prevAppId = this.contextService.selectedApplicationId();

      if (errorsOnly !== null) {
        this.errorsOnly.set(errorsOnly === 'true');
      }
      if (minDurationMs !== null) {
        this.minDurationMs.set(minDurationMs);
      }
      if (appId) {
        this.contextService.setApplication?.(appId);
      }

      if (initialized && (!appId || appId === prevAppId)) {
        this.applyFilters();
      }
      initialized = true;
    });

    const rawSearch = this.route?.snapshot?.queryParamMap?.get('search');
    if (rawSearch) {
      this.searchQuery.set(rawSearch);
    }

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const range = this.contextService.selectedTimeRange();
      const env = this.contextService.selectedEnvironment?.() ?? null;
      void range;
      void env;
      untracked(() => {
        this.pageIndex.set(0);
        this.loadTraces(appIds);
      });
    });
  }

  applyFilters(): void {
    this.pageIndex.set(0);
    this.loadTraces();
  }

  onPageChange(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
    this.loadTraces();
  }

  openTrace(trace: TraceSummaryDto): void {
    void this.router.navigate(['/traces', trace.traceId]);
  }

  loadTraces(appIds: readonly string[] = this.contextService.selectedApplicationIds()): void {
    this.isLoading.set(true);
    const { from, to } = this.contextService.getTimeWindow();
    const rawMin = this.minDurationMs();
    const minStr = rawMin === null || rawMin === undefined ? '' : String(rawMin).trim();
    const minDuration = minStr.length > 0 ? Number(minStr) : null;

    this.activeTracesSub?.unsubscribe();
    this.activeTracesSub = this.telemetryService
      .searchTraces({
        applicationIds: appIds,
        environment: this.contextService.selectedEnvironment?.() ?? null,
        from,
        to,
        errorsOnly: this.errorsOnly(),
        minDurationMs: Number.isFinite(minDuration) ? minDuration : null,
        search: this.searchQuery().trim() || null,
        page: this.pageIndex() + 1,
        pageSize: this.pageSize(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (page) => {
          this.traces.set(page.items);
          this.totalCount.set(page.totalCount);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load traces.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }
}
