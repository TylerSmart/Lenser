import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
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
    MatProgressSpinnerModule,
  ],
  selector: 'app-traces-page',
  templateUrl: './traces-page.component.html',
  styleUrl: './traces-page.component.scss',
})
export class TracesPageComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly searchQuery = signal('');
  protected readonly errorsOnly = signal(false);
  protected readonly minDurationMs = signal('');
  protected readonly traces = signal<TraceSummaryDto[]>([]);
  protected readonly isLoading = signal(true);

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const range = this.contextService.selectedTimeRange();
      void range;
      this.loadTraces(appId);
    });
  }

  loadTraces(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    const { from, to } = this.contextService.getTimeWindow();
    const minDuration = this.minDurationMs().trim() ? Number(this.minDurationMs()) : null;

    this.telemetryService
      .searchTraces({
        applicationId: appId,
        from,
        to,
        errorsOnly: this.errorsOnly(),
        minDurationMs: Number.isFinite(minDuration) ? minDuration : null,
        search: this.searchQuery().trim() || null,
        page: 1,
        pageSize: 50,
      })
      .subscribe({
        next: (page) => {
          this.traces.set(page.items);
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
