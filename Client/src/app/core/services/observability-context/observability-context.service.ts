import { Service, computed, inject, signal } from '@angular/core';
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
  readonly selectedApplicationIds = signal<readonly string[]>([]);
  readonly selectedApplicationId = computed<string | null>(() => {
    const ids = this.selectedApplicationIds();
    return ids.length === 1 ? ids[0] : null;
  });
  readonly selectedEnvironment = signal<number | null>(null);
  readonly selectedTimeRange = signal<TimeRangePreset>('24h');

  loadApplications(): void {
    this.applicationService
      .getApplications()
      .pipe(
        tap((apps) => {
          this.applications.set(apps);
          const valid = new Set(apps.map((a) => a.id));
          const curr = this.selectedApplicationIds();
          if (curr.some((id) => !valid.has(id))) {
            this.setApplications(curr.filter((id) => valid.has(id)));
          }
        }),
        catchError(() => of([])),
      )
      .subscribe();
  }

  setApplications(ids: readonly string[] | null | undefined): void {
    const next = Array.from(new Set((ids ?? []).map((x) => x.trim()).filter(Boolean)));
    const curr = this.selectedApplicationIds();
    if (curr.length === next.length && curr.every((v, i) => v === next[i])) {
      return;
    }
    this.selectedApplicationIds.set(next);
  }

  setApplication(id: string | null): void {
    this.setApplications(id ? [id] : []);
  }

  matchesApplication(applicationId: string | null | undefined): boolean {
    const ids = this.selectedApplicationIds();
    if (ids.length === 0) {
      return true;
    }
    return !!applicationId && ids.includes(applicationId);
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
