import { Service, inject, signal } from '@angular/core';
import { catchError, of, tap } from 'rxjs';
import { ApplicationDto, TimeRangePreset } from '../../models/observability.models';
import { ApplicationService } from '../application/application.service';

const RANGE_MS: Record<TimeRangePreset, number> = {
  '15m': 15 * 60 * 1000,
  '1h': 60 * 60 * 1000,
  '6h': 6 * 60 * 60 * 1000,
  '24h': 24 * 60 * 60 * 1000,
  '7d': 7 * 24 * 60 * 60 * 1000,
  '30d': 30 * 24 * 60 * 60 * 1000,
  '90d': 90 * 24 * 60 * 60 * 1000,
};

@Service()
export class ObservabilityContextService {
  private readonly applicationService = inject(ApplicationService);

  readonly applications = signal<ApplicationDto[]>([]);
  readonly selectedApplicationId = signal<string | null>(null);
  readonly selectedEnvironment = signal<number | null>(null);
  readonly selectedTimeRange = signal<TimeRangePreset>('24h');

  loadApplications(): void {
    this.applicationService
      .getApplications()
      .pipe(
        tap((apps) => this.applications.set(apps)),
        catchError(() => of([])),
      )
      .subscribe();
  }

  setApplication(id: string | null): void {
    this.selectedApplicationId.set(id || null);
  }

  setEnvironment(env: number | null): void {
    this.selectedEnvironment.set(env);
  }

  setTimeRange(range: TimeRangePreset): void {
    this.selectedTimeRange.set(range);
  }

  getWindowMinutes(): number {
    return Math.round(RANGE_MS[this.selectedTimeRange()] / 60_000);
  }

  getTimeWindow(): { from: string; to: string } {
    const to = new Date();
    const from = new Date(to.getTime() - RANGE_MS[this.selectedTimeRange()]);
    return { from: from.toISOString(), to: to.toISOString() };
  }
}
