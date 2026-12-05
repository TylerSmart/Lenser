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
    const window = service.getTimeWindow();
    expect(new Date(window.to).getTime() - new Date(window.from).getTime()).toBeCloseTo(
      60 * 60 * 1000,
      -2,
    );
  });
});
