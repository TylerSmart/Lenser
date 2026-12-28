import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { LiveTelemetryEventDto } from '../../../core/models/observability.models';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { LiveTailPageComponent } from './live-tail-page.component';

describe('LiveTailPageComponent', () => {
  let fixture: ComponentFixture<LiveTailPageComponent>;

  beforeEach(async () => {
    const eventsSig = signal<readonly LiveTelemetryEventDto[]>([
      {
        id: 'ev-1',
        kind: 1,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T12:00:00Z',
        severity: 'info',
        title: 'GET /api/hosts (200)',
        summary: '4.2 ms',
        traceId: 'trace-123',
        issueId: null,
        hostNodeId: null,
        incidentId: null,
        logLevel: null,
      },
      {
        id: 'ev-metric',
        kind: 3,
        applicationId: 'app-1',
        applicationName: 'Lenser',
        timestamp: '2026-12-05T12:00:01Z',
        severity: 'info',
        title: 'Host Metric Heartbeat',
        summary: 'CPU 12%',
        traceId: null,
        issueId: null,
        hostNodeId: 'h-1',
        incidentId: null,
        logLevel: null,
      },
    ]);

    await TestBed.configureTestingModule({
      imports: [LiveTailPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: LiveTailService,
          useValue: {
            events: eventsSig,
            paused: signal(false),
            connectionState: signal<'Connected'>('Connected'),
            connect: vi.fn().mockResolvedValue(undefined),
            togglePause: vi.fn(),
            clear: vi.fn(),
          },
        },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LiveTailPageComponent);
    fixture.detectChanges();
  });

  it('connects to live tail, hides HostMetric noise by default, and shows when toggled', () => {
    expect(fixture.nativeElement.textContent).toContain('Connected');
    expect(fixture.nativeElement.textContent).toContain('GET /api/hosts (200)');
    expect(fixture.nativeElement.textContent).not.toContain('Host Metric Heartbeat');

    const toggle = fixture.nativeElement.querySelector(
      '[data-testid="live-tail-host-metrics-toggle"] input',
    ) as HTMLInputElement;
    toggle.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Host Metric Heartbeat');
  });
});
