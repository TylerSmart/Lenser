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
});
