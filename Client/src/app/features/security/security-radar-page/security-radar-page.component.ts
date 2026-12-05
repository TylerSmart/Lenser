import { DatePipe } from '@angular/common';
import { Component, effect, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '../../../core/api/api-error';
import { SecurityRadarOverviewDto } from '../../../core/models/observability.models';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SecurityService } from '../../../core/services/security/security.service';

@Component({
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-security-radar-page',
  templateUrl: './security-radar-page.component.html',
  styleUrl: './security-radar-page.component.scss',
})
export class SecurityRadarPageComponent {
  private readonly securityService = inject(SecurityService);
  private readonly contextService = inject(ObservabilityContextService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly radar = signal<SecurityRadarOverviewDto | null>(null);
  protected readonly isLoading = signal(true);

  constructor() {
    effect(() => {
      const appId = this.contextService.selectedApplicationId();
      const range = this.contextService.selectedTimeRange();
      void range;
      this.loadRadar(appId);
    });
  }

  loadRadar(appId = this.contextService.selectedApplicationId()): void {
    this.isLoading.set(true);
    this.securityService
      .getRadarOverview({
        applicationId: appId,
        windowMinutes: this.contextService.getWindowMinutes(),
      })
      .subscribe({
        next: (data) => {
          this.radar.set(data);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to load security radar.'), 'Close', {
            duration: 3000,
          });
        },
      });
  }
}
