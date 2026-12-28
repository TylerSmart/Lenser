import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';
import { MonitorDetailPageComponent } from './monitor-detail-page.component';

describe('MonitorDetailPageComponent', () => {
  it('loads monitor detail and probe history', async () => {
    const mockSynthetics = {
      getMonitorDetail: vi.fn().mockReturnValue(
        of({
          monitor: {
            id: 'm-1',
            applicationId: null,
            applicationName: null,
            name: 'Orders Probe',
            monitorType: 0,
            targetUrlOrHost: 'mock://up',
            expectedStatusCode: 200,
            expectedBodySubstring: null,
            intervalSeconds: 60,
            timeoutSeconds: 10,
            sslWarningDays: 14,
            isEnabled: true,
            lastStatus: 0,
            lastCheckedAt: '2026-12-28T00:00:00Z',
            lastLatencyMs: 24,
            lastStatusCode: 200,
            lastError: null,
            sslExpiresAt: null,
            sslDaysRemaining: null,
            consecutiveFailures: 0,
            uptimePercent24h: 100,
            recentChecks: [],
            createdAt: '2026-12-28T00:00:00Z',
            modifiedAt: '2026-12-28T00:00:00Z',
          },
          checkHistory: [
            {
              timestamp: '2026-12-28T00:00:00Z',
              status: 0,
              statusCode: 200,
              latencyMs: 24,
              errorMessage: null,
              sslExpiresAt: null,
              sslDaysRemaining: null,
            },
          ],
        }),
      ),
      runCheck: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [MonitorDetailPageComponent],
      providers: [
        provideRouter([]),
        { provide: SyntheticsService, useValue: mockSynthetics },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
            hasRole: () => true,
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(convertToParamMap({ id: 'm-1' })) },
        },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<MonitorDetailPageComponent> = TestBed.createComponent(
      MonitorDetailPageComponent,
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Orders Probe');
    expect(fixture.nativeElement.textContent).toContain('mock://up');
  });
});
