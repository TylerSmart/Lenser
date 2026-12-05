import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SecurityService } from '../../../core/services/security/security.service';
import { SecurityRadarPageComponent } from './security-radar-page.component';

describe('SecurityRadarPageComponent', () => {
  let fixture: ComponentFixture<SecurityRadarPageComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SecurityRadarPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: SecurityService,
          useValue: {
            getRadarOverview: vi.fn().mockReturnValue(
              of({
                windowMinutes: 1440,
                totalThreatEvents: 12,
                exploitProbeEvents: 9,
                authFailureEvents: 3,
                distinctOffendingIps: 2,
                tagBreakdown: [{ tagName: 'DotEnvProbe', count: 9 }],
                topOffendingIps: [
                  {
                    clientIp: '198.51.100.77',
                    probeCount: 9,
                    authFailureCount: 0,
                    threatTags: ['DotEnvProbe'],
                    lastSeenAt: '2026-12-05T10:00:00Z',
                    samplePath: '/.env',
                    sampleTraceId: 'trace-1',
                  },
                ],
                targetedPaths: [
                  {
                    path: '/.env',
                    hitCount: 9,
                    lastStatusCode: 404,
                    threatTags: ['DotEnvProbe'],
                  },
                ],
                recentThreatRequests: [],
              }),
            ),
          },
        },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
            selectedTimeRange: signal('24h'),
            getWindowMinutes: () => 1440,
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SecurityRadarPageComponent);
    fixture.detectChanges();
  });

  it('renders passive security radar offending IPs and targeted paths', () => {
    expect(fixture.nativeElement.textContent).toContain('Passive Security Threat Radar');
    expect(fixture.nativeElement.textContent).toContain('198.51.100.77');
    expect(fixture.nativeElement.textContent).toContain('/.env');
  });
});
