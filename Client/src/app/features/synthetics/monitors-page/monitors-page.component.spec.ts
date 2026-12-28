import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';
import { MonitorsPageComponent } from './monitors-page.component';

describe('MonitorsPageComponent', () => {
  it('renders configured synthetic monitors and TLS certificate expiry pill', async () => {
    const mockSynthetics = {
      getMonitors: vi.fn().mockReturnValue(
        of([
          {
            id: 'm-1',
            applicationId: null,
            applicationName: null,
            name: 'Public Storefront',
            monitorType: 0,
            targetUrlOrHost: 'mock://ssl-expiring',
            expectedStatusCode: 200,
            expectedBodySubstring: null,
            intervalSeconds: 60,
            timeoutSeconds: 10,
            sslWarningDays: 14,
            isEnabled: true,
            lastStatus: 0,
            lastCheckedAt: '2026-12-28T00:00:00Z',
            lastLatencyMs: 32,
            lastStatusCode: 200,
            lastError: null,
            sslExpiresAt: '2027-01-02T00:00:00Z',
            sslDaysRemaining: 5,
            consecutiveFailures: 0,
            uptimePercent24h: 100,
            recentChecks: [
              {
                timestamp: '2026-12-28T00:00:00Z',
                status: 0,
                statusCode: 200,
                latencyMs: 32,
                errorMessage: null,
                sslExpiresAt: '2027-01-02T00:00:00Z',
                sslDaysRemaining: 5,
              },
            ],
            createdAt: '2026-12-28T00:00:00Z',
            modifiedAt: '2026-12-28T00:00:00Z',
          },
        ]),
      ),
      runCheck: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [MonitorsPageComponent],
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
        {
          provide: ObservabilityContextService,
          useValue: { selectedApplicationIds: signal<readonly string[]>([]) },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<MonitorsPageComponent> =
      TestBed.createComponent(MonitorsPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Public Storefront');
    expect(fixture.nativeElement.textContent).toContain('TLS 5d left');
  });
});
