import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { ApplicationService } from '../application/application.service';
import { ObservabilityContextService } from './observability-context.service';

describe('ObservabilityContextService', () => {
  it('loads applications and computes time windows', () => {
    const mockAppService = {
      getApplications: vi.fn().mockReturnValue(of([{ id: 'app-1', name: 'Lenser' }])),
    };

    TestBed.configureTestingModule({
      providers: [
        ObservabilityContextService,
        { provide: ApplicationService, useValue: mockAppService },
      ],
    });

    const service = TestBed.inject(ObservabilityContextService);
    service.loadApplications();

    expect(service.applications()).toHaveLength(1);
    service.setApplication('app-1');
    service.setTimeRange('1h');
    expect(service.selectedApplicationId()).toBe('app-1');
    expect(service.selectedApplicationIds()).toEqual(['app-1']);
    const window = service.getTimeWindow();
    expect(new Date(window.to).getTime() - new Date(window.from).getTime()).toBeCloseTo(
      60 * 60 * 1000,
      -2,
    );
  });

  it('supports multi-application selection, deduplication, matching, and deleted app pruning', () => {
    const apps = [
      { id: 'app-1', name: 'Alpha' },
      { id: 'app-2', name: 'Beta' },
      { id: 'app-3', name: 'Gamma' },
    ];
    const mockAppService = {
      getApplications: vi.fn().mockReturnValue(of(apps)),
    };

    TestBed.configureTestingModule({
      providers: [
        ObservabilityContextService,
        { provide: ApplicationService, useValue: mockAppService },
      ],
    });

    const service = TestBed.inject(ObservabilityContextService);
    service.loadApplications();

    expect(service.selectedApplicationIds()).toEqual([]);
    expect(service.selectedApplicationId()).toBeNull();
    expect(service.matchesApplication('app-3')).toBe(true);

    service.setApplications(['app-1', 'app-2', 'app-1', '']);
    expect(service.selectedApplicationIds()).toEqual(['app-1', 'app-2']);
    expect(service.selectedApplicationId()).toBeNull();
    expect(service.matchesApplication('app-1')).toBe(true);
    expect(service.matchesApplication('app-2')).toBe(true);
    expect(service.matchesApplication('app-3')).toBe(false);

    // Pruning deleted app-2 when applications list reloads
    mockAppService.getApplications.mockReturnValue(of([{ id: 'app-1', name: 'Alpha' }]));
    service.loadApplications();
    expect(service.selectedApplicationIds()).toEqual(['app-1']);
    expect(service.selectedApplicationId()).toBe('app-1');
  });

  it('manages data granularity presets and clamps unsupported increments when time range widens or narrows', () => {
    const mockAppService = {
      getApplications: vi.fn().mockReturnValue(of([])),
    };

    TestBed.configureTestingModule({
      providers: [
        ObservabilityContextService,
        { provide: ApplicationService, useValue: mockAppService },
      ],
    });

    const service = TestBed.inject(ObservabilityContextService);
    expect(service.selectedTimeRange()).toBe('24h');
    expect(service.selectedGranularity()).toBe('auto');
    expect(service.getBucketMinutes()).toBeNull();
    expect(service.getEffectiveBucketMinutes()).toBe(60);
    expect(service.availableGranularities().map((g) => g.value)).toEqual([
      'auto',
      '1m',
      '5m',
      '15m',
      '1h',
      '6h',
    ]);

    service.setGranularity('5m');
    expect(service.selectedGranularity()).toBe('5m');
    expect(service.getBucketMinutes()).toBe(5);
    expect(service.getEffectiveBucketMinutes()).toBe(5);

    // Switching to 7d keeps 5m allowed (10080 / 5 = 2016 <= 2160)
    service.setTimeRange('7d');
    expect(service.selectedGranularity()).toBe('5m');

    // Switching to 30d clamps 5m (43200 / 5 > 2160) back to 'auto'
    service.setTimeRange('30d');
    expect(service.selectedGranularity()).toBe('auto');
    expect(service.getEffectiveBucketMinutes()).toBe(360);

    service.setEnvironment(1);
    expect(service.selectedEnvironment()).toBe(1);

    service.setCustomRange('2026-12-27T00:00', '2026-12-27T06:00');
    expect(service.selectedTimeRange()).toBe('custom');
    expect(service.getWindowMinutes()).toBe(360);
  });
});
