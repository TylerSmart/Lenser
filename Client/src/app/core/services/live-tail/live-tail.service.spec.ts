import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import { LiveTailService } from './live-tail.service';

describe('LiveTailService', () => {
  let service: LiveTailService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        LiveTailService,
        {
          provide: AuthService,
          useValue: { token: signal<string | null>(null) },
        },
      ],
    });
    service = TestBed.inject(LiveTailService);
  });

  it('buffers incoming events while paused and flushes on resume', () => {
    service.ingestIncomingBatch([
      {
        id: '1',
        kind: 0,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T00:00:00Z',
        severity: 'info',
        title: '[Information] Startup',
        summary: 'Ready',
        traceId: null,
        issueId: null,
        hostNodeId: null,
        incidentId: null,
        logLevel: 2,
      },
    ]);
    expect(service.events().length).toBe(1);

    service.togglePause();
    expect(service.paused()).toBe(true);

    service.ingestIncomingBatch([
      {
        id: '2',
        kind: 1,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T00:00:05Z',
        severity: 'warning',
        title: 'GET /api/fail (404)',
        summary: '12 ms',
        traceId: 'trace-1',
        issueId: null,
        hostNodeId: null,
        incidentId: null,
        logLevel: null,
      },
    ]);
    expect(service.events().length).toBe(1);

    service.togglePause();
    expect(service.paused()).toBe(false);
    expect(service.events().length).toBe(2);

    service.clear();
    expect(service.events().length).toBe(0);
  });
});
