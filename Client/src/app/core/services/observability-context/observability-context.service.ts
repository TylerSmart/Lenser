import { Service, computed, inject, signal } from '@angular/core';
import { catchError, of, tap } from 'rxjs';
import {
  ApplicationDto,
  TimeGranularityPreset,
  TimeRangePreset,
} from '../../models/observability.models';
import { ApplicationService } from '../application/application.service';

export interface GranularityOption {
  readonly value: TimeGranularityPreset;
  readonly label: string;
}

const MAX_TIME_SERIES_BUCKETS = 2160;

const GRANULARITY_PRESETS: readonly {
  readonly value: Exclude<TimeGranularityPreset, 'auto'>;
  readonly minutes: number;
  readonly label: string;
}[] = [
  { value: '1m', minutes: 1, label: 'Every 1m' },
  { value: '5m', minutes: 5, label: 'Every 5m' },
  { value: '15m', minutes: 15, label: 'Every 15m' },
  { value: '1h', minutes: 60, label: 'Every 1h' },
  { value: '6h', minutes: 360, label: 'Every 6h' },
  { value: '1d', minutes: 1440, label: 'Every 1d' },
];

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
  readonly selectedGranularity = signal<TimeGranularityPreset>('auto');

  readonly availableGranularities = computed<readonly GranularityOption[]>(() => {
    const windowMinutes = Math.round(RANGE_MS[this.selectedTimeRange()] / 60_000);
    const autoMinutes = this.getAutoBucketMinutes(windowMinutes);
    const options: GranularityOption[] = [
      { value: 'auto', label: `Auto (${this.formatBucketMinutes(autoMinutes)})` },
    ];
    for (const preset of GRANULARITY_PRESETS) {
      if (this.isGranularityAllowed(preset.value, windowMinutes)) {
        options.push({ value: preset.value, label: preset.label });
      }
    }
    return options;
  });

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
    const windowMinutes = Math.round(RANGE_MS[range] / 60_000);
    if (!this.isGranularityAllowed(this.selectedGranularity(), windowMinutes)) {
      this.selectedGranularity.set('auto');
    }
  }

  setGranularity(preset: TimeGranularityPreset): void {
    if (this.isGranularityAllowed(preset)) {
      this.selectedGranularity.set(preset);
      return;
    }
    this.selectedGranularity.set('auto');
  }

  getAutoBucketMinutes(windowMinutes = this.getWindowMinutes()): number {
    if (windowMinutes <= 60) return 1;
    if (windowMinutes <= 360) return 5;
    if (windowMinutes <= 10080) return 60;
    if (windowMinutes <= 43200) return 360;
    return 1440;
  }

  formatBucketMinutes(minutes: number): string {
    switch (minutes) {
      case 1:
        return '1m';
      case 5:
        return '5m';
      case 15:
        return '15m';
      case 60:
        return '1h';
      case 360:
        return '6h';
      case 1440:
        return '1d';
      default:
        return minutes >= 60 ? `${Math.round(minutes / 60)}h` : `${minutes}m`;
    }
  }

  isGranularityAllowed(
    preset: TimeGranularityPreset,
    windowMinutes = this.getWindowMinutes(),
  ): boolean {
    if (preset === 'auto') {
      return true;
    }
    const found = GRANULARITY_PRESETS.find((p) => p.value === preset);
    if (!found) {
      return false;
    }
    return (
      found.minutes < windowMinutes && windowMinutes / found.minutes <= MAX_TIME_SERIES_BUCKETS
    );
  }

  getBucketMinutes(): number | null {
    const preset = this.selectedGranularity();
    if (preset === 'auto') {
      return null;
    }
    const found = GRANULARITY_PRESETS.find((p) => p.value === preset);
    return found ? found.minutes : null;
  }

  getEffectiveBucketMinutes(): number {
    return this.getBucketMinutes() ?? this.getAutoBucketMinutes();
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
