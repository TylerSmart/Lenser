import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { IssuesPageComponent } from './issues-page.component';

describe('IssuesPageComponent', () => {
  it('loads and displays exception issues', async () => {
    const mockIssues = {
      searchIssues: vi.fn().mockReturnValue(
        of({
          items: [
            {
              id: 'i-1',
              applicationId: 'a-1',
              applicationName: 'Storefront',
              fingerprintHash: 'fp1',
              exceptionType: 'Error',
              title: 'Error: boom',
              culprit: 'submitOrder (checkout.component.ts:4)',
              sourceRole: 1,
              status: 0,
              isRegressed: true,
              regressionCount: 1,
              occurrenceCount: 3,
              resolvedInVersion: '1.0.0',
              lastSeenVersion: '1.1.0',
              firstSeenAt: '2026-12-05T00:00:00Z',
              lastSeenAt: '2026-12-05T00:01:00Z',
            },
          ],
          totalCount: 1,
          pageNumber: 1,
          pageSize: 50,
          totalPages: 1,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
      updateIssueStatus: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [IssuesPageComponent],
      providers: [
        provideRouter([]),
        { provide: IssueService, useValue: mockIssues },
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
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<IssuesPageComponent> =
      TestBed.createComponent(IssuesPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Error: boom');
    expect(fixture.nativeElement.textContent).toContain('Regressed (1)');
    expect(fixture.nativeElement.querySelector('table[mat-table]')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="issues-paginator"]')).not.toBeNull();

    fixture.componentInstance.onPageChange({
      pageIndex: 1,
      pageSize: 10,
      length: 35,
      previousPageIndex: 0,
    });
    expect(mockIssues.searchIssues).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 2, pageSize: 10 }),
    );
  });

  it('normalizes prefixed versions without rendering double-v', () => {
    const mockIssues = {
      searchIssues: vi.fn().mockReturnValue(
        of({
          items: [
            {
              id: 'i-2',
              applicationId: 'a-1',
              applicationName: 'Storefront',
              fingerprintHash: 'fp2',
              exceptionType: 'Error',
              title: 'Error: normalized version',
              culprit: 'checkout.component.ts:4',
              sourceRole: 1,
              status: 0,
              isRegressed: false,
              regressionCount: 0,
              occurrenceCount: 1,
              resolvedInVersion: null,
              lastSeenVersion: 'v1.12.2',
              firstSeenAt: '2026-12-05T00:00:00Z',
              lastSeenAt: '2026-12-05T00:01:00Z',
            },
          ],
          totalCount: 1,
          pageNumber: 1,
          pageSize: 25,
          totalPages: 1,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
      updateIssueStatus: vi.fn(),
    };

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [IssuesPageComponent],
      providers: [
        provideRouter([]),
        { provide: IssueService, useValue: mockIssues },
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
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    });

    const fixture: ComponentFixture<IssuesPageComponent> =
      TestBed.createComponent(IssuesPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('v1.12.2');
    expect(fixture.nativeElement.textContent).not.toContain('vv1.12.2');
  });
});
