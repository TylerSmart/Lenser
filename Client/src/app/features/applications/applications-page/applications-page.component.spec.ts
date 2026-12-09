import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ApplicationService } from '../../../core/services/application/application.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { ApplicationsPageComponent } from './applications-page.component';

describe('ApplicationsPageComponent', () => {
  let fixture: ComponentFixture<ApplicationsPageComponent>;

  beforeEach(async () => {
    const mockAppService = {
      getApplications: vi.fn().mockReturnValue(
        of([
          {
            id: 'app-1',
            name: 'Lenser',
            slug: 'lenser',
            environment: 0,
            description: 'Self-monitor',
            isSystemSelfMonitor: true,
            logRetentionDays: null,
            requestRetentionDays: null,
            issueRetentionDays: null,
            lastSeenAt: null,
            healthStatus: 0,
            activeKeyCount: 0,
            requestCount24h: 12,
            errorCount24h: 0,
            avgLatencyMs24h: 4.5,
            p95LatencyMs24h: 8.2,
            createdAt: '2026-12-05T00:00:00Z',
            modifiedAt: '2026-12-05T00:00:00Z',
          },
        ]),
      ),
      getIngestionKeys: vi.fn().mockReturnValue(of([])),
    };

    await TestBed.configureTestingModule({
      imports: [ApplicationsPageComponent],
      providers: [
        provideRouter([]),
        { provide: ApplicationService, useValue: mockAppService },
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
        { provide: ObservabilityContextService, useValue: { applications: signal([]) } },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ApplicationsPageComponent);
    fixture.detectChanges();
  });

  it('renders Lenser application and its keys panel', () => {
    expect(fixture.nativeElement.textContent).toContain('Lenser');
    expect(fixture.nativeElement.textContent).toContain('System Self-Monitor');
  });
});
