import { DatePipe, DecimalPipe } from '@angular/common';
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
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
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
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTabsModule,
  ],
  selector: 'app-explorer-page',
  templateUrl: './explorer-page.component.html',
  styleUrl: './explorer-page.component.scss',
})
export class ExplorerPageComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatLevel = formatLogLevelLabel;

  protected readonly activeTabIndex = signal(0);
  protected readonly searchQuery = signal('');
  protected readonly statusGroup = signal('');
  protected readonly threatOnly = signal(false);
  protected readonly minLogLevel = signal<number | null>(null);

  protected readonly requests = signal<InboundRequestSummaryDto[]>([]);
  protected readonly requestsTotal = signal(0);
  protected readonly logs = signal<LogEntryDto[]>([]);
  protected readonly logsTotal = signal(0);
  protected readonly isLoading = signal(true);

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const range = this.contextService.selectedTimeRange();
      void range;
      this.loadAll(appId);
    });
  }

  loadAll(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    const { from, to } = this.contextService.getTimeWindow();

    this.telemetryService
      .searchRequests({
        applicationId: appId,
        from,
        to,
        statusGroup: this.statusGroup() || null,
        threatOnly: this.threatOnly(),
        search: this.searchQuery().trim() || null,
        page: 1,
        pageSize: 50,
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

    this.telemetryService
      .searchLogs({
        applicationId: appId,
        from,
        to,
        minLevel: this.minLogLevel(),
        search: this.searchQuery().trim() || null,
        page: 1,
        pageSize: 50,
      })
      .subscribe({
        next: (page) => {
          this.logs.set(page.items);
          this.logsTotal.set(page.totalCount);
        },
        error: () => {
          // Request call surfaces errors
        },
      });
  }

  openRequestDetail(req: InboundRequestSummaryDto): void {
    this.telemetryService.getRequestById(req.id).subscribe({
      next: (detail) => {
        this.dialog.open(RequestDetailDialogComponent, {
          width: '720px',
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
