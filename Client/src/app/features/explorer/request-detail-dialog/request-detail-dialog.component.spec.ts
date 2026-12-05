import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { RequestDetailDialogComponent } from './request-detail-dialog.component';

describe('RequestDetailDialogComponent', () => {
  it('renders redacted headers, body, and threat tags', async () => {
    await TestBed.configureTestingModule({
      imports: [RequestDetailDialogComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        {
          provide: MAT_DIALOG_DATA,
          useValue: {
            id: 'r-1',
            traceId: '0123456789abcdef0123456789abcdef',
            spanId: '0123456789abcdef',
            parentSpanId: null,
            applicationId: 'a-1',
            applicationName: 'WhereHouse',
            hostNodeId: null,
            hostName: null,
            timestamp: '2026-12-05T00:00:00Z',
            method: 'POST',
            routeTemplate: '/api/auth/login',
            path: '/api/auth/login',
            queryString: null,
            statusCode: 401,
            durationMs: 22.4,
            clientIp: '10.0.0.2',
            userAgent: 'curl/8.0',
            authenticatedUserId: null,
            requestHeadersJson: '{"Authorization":"[REDACTED]"}',
            responseHeadersJson: null,
            requestBody: '{"password":"[REDACTED]"}',
            responseBody: null,
            requestSizeBytes: 32,
            responseSizeBytes: 0,
            isBodyTruncated: false,
            threatTags: 128,
            threatTagNames: ['AuthFailure'],
            appVersion: '1.0.0',
          },
        },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<RequestDetailDialogComponent> = TestBed.createComponent(
      RequestDetailDialogComponent,
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('[REDACTED]');
    expect(fixture.nativeElement.textContent).toContain('AuthFailure');
    expect(fixture.nativeElement.textContent).toContain(
      'TraceId: 0123456789abcdef0123456789abcdef',
    );
  });
});
