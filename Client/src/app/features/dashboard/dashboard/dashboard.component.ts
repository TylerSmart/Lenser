import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  ObservabilityOverviewDto,
  formatEnvironmentLabel,
  formatHealthLabel,
  formatLogLevelLabel,
} from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { ApplicationDialogComponent } from '../../applications/application-dialog/application-dialog.component';

@Component({
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-dashboard',
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.scss',
})
export class DashboardComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly formatEnv = formatEnvironmentLabel;
  protected readonly formatHealth = formatHealthLabel;
  protected readonly formatLevel = formatLogLevelLabel;

  protected readonly overview = signal<ObservabilityOverviewDto | null>(null);
  protected readonly isLoading = signal(true);

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const range = this.contextService.selectedTimeRange();
      void range;
      this.loadOverview(appId);
    });
  }

  loadOverview(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    this.telemetryService
      .getOverview({
        applicationId: appId,
        windowMinutes: this.contextService.getWindowMinutes(),
      })
      .subscribe({
        next: (data) => {
          this.overview.set(data);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load overview telemetry.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }

  openRegisterApplication(): void {
    const ref = this.dialog.open(ApplicationDialogComponent, { width: '520px' });
    ref.afterClosed().subscribe((created: ApplicationDto | null) => {
      if (created) {
        this.contextService.loadApplications();
        this.loadOverview();
        this.snackBar.open(`Registered ${created.name}.`, 'Close', { duration: 2500 });
      }
    });
  }
}
