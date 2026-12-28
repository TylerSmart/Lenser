import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { IssueDetailPageComponent } from './issue-detail-page.component';

describe('IssueDetailPageComponent', () => {
  it('renders resolved TypeScript frames, source context, and breadcrumbs', async () => {
    const mockIssues = {
      getIssueDetail: vi.fn().mockReturnValue(
        of({
          issue: {
            id: 'i-1',
            applicationId: 'a-1',
            applicationName: 'Storefront',
            fingerprintHash: 'fp1',
            exceptionType: 'Error',
            title: 'Error: boom',
            culprit: 'submitOrder (checkout.component.ts:4)',
            sourceRole: 1,
            status: 0,
            isRegressed: false,
            regressionCount: 0,
            occurrenceCount: 1,
            resolvedInVersion: null,
            lastSeenVersion: '1.0.0',
            firstSeenAt: '2026-12-05T00:00:00Z',
            lastSeenAt: '2026-12-05T00:00:00Z',
          },
          latestOccurrence: {
            id: 'o-1',
            exceptionIssueId: 'i-1',
            traceId: null,
            inboundRequestId: null,
            sourceRole: 1,
            exceptionType: 'Error',
            message: 'boom',
            stackTrace: 'Error: boom',
            frames: [
              {
                rawFrame: 'at e (chunk.js:1:21)',
                functionName: 'submitOrder',
                filePath: 'src/app/checkout/checkout.component.ts',
                lineNumber: 4,
                columnNumber: 5,
                isResolved: true,
                isInApp: true,
                preContext: ['submitOrder() {'],
                contextLine: "throw new Error('boom');",
                postContext: ['}'],
              },
            ],
            innerExceptionsJson: null,
            breadcrumbsJson: JSON.stringify([
              {
                timestamp: '2026-12-05T00:00:00Z',
                category: 'ui.click',
                level: 'info',
                message: 'Clicked Pay Now',
              },
            ]),
            requestPath: null,
            browserUrl: 'https://shop.local/checkout',
            clientIp: '127.0.0.1',
            userAgent: 'Mozilla/5.0',
            appVersion: '1.0.0',
            timestamp: '2026-12-05T00:00:00Z',
          },
          recentOccurrences: [],
        }),
      ),
      updateIssueStatus: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [IssueDetailPageComponent],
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
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(convertToParamMap({ id: 'i-1' })) },
        },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<IssueDetailPageComponent> =
      TestBed.createComponent(IssueDetailPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('src/app/checkout/checkout.component.ts');
    expect(fixture.nativeElement.textContent).toContain("throw new Error('boom');");
    expect(fixture.nativeElement.textContent).toContain('Clicked Pay Now');
  });

  it('normalizes already-prefixed lastSeenVersion without rendering vv', async () => {
    const mockIssues = {
      getIssueDetail: vi.fn().mockReturnValue(
        of({
          issue: {
            id: 'i-2',
            applicationId: 'a-1',
            applicationName: 'Storefront',
            fingerprintHash: 'fp2',
            exceptionType: 'Error',
            title: 'Error: version check',
            culprit: 'checkout.component.ts:4',
            sourceRole: 1,
            status: 0,
            isRegressed: false,
            regressionCount: 0,
            occurrenceCount: 1,
            resolvedInVersion: null,
            lastSeenVersion: 'v1.12.2',
            firstSeenAt: '2026-12-05T00:00:00Z',
            lastSeenAt: '2026-12-05T00:00:00Z',
          },
          latestOccurrence: null,
          recentOccurrences: [],
        }),
      ),
      updateIssueStatus: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [IssueDetailPageComponent],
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
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(convertToParamMap({ id: 'i-2' })) },
        },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<IssueDetailPageComponent> =
      TestBed.createComponent(IssueDetailPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Last seen v1.12.2');
    expect(fixture.nativeElement.textContent).not.toContain('vv1.12.2');
  });
});
