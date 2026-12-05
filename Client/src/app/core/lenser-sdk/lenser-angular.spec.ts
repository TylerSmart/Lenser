import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ErrorHandler } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  LENSER_CONFIG,
  LenserClientService,
  LenserErrorHandler,
  lenserInterceptor,
} from '@tylersmart/lenser-angular';

describe('@tylersmart/lenser-angular SDK', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let lenser: LenserClientService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        { provide: LENSER_CONFIG, useValue: { appVersion: '1.2.3', enabled: true } },
        LenserClientService,
        { provide: ErrorHandler, useClass: LenserErrorHandler },
        provideHttpClient(withInterceptors([lenserInterceptor])),
        provideHttpClientTesting(),
      ],
    });

    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    lenser = TestBed.inject(LenserClientService);
  });

  afterEach(() => {
    httpMock.verify();
    lenser.destroy();
  });

  it('injects W3C traceparent header on API calls and skips /api/_lenser/ingest', () => {
    http.get('/api/applications').subscribe();
    const apiReq = httpMock.expectOne('/api/applications');
    const tp = apiReq.request.headers.get('traceparent');
    expect(tp).toMatch(/^00-[0-9a-f]{32}-[0-9a-f]{16}-01$/);
    apiReq.flush([]);

    http.post('/api/_lenser/ingest', {}).subscribe();
    const relayReq = httpMock.expectOne('/api/_lenser/ingest');
    expect(relayReq.request.headers.has('traceparent')).toBe(false);
    relayReq.flush({ accepted: true });

    const payload = lenser.drainPayload() as { spans?: unknown[] } | null;
    expect(payload?.spans?.length).toBe(1);
  });

  it('caps breadcrumbs at 25 and captures exceptions with breadcrumbs', () => {
    for (let i = 0; i < 30; i++) {
      lenser.addBreadcrumb('ui.click', 'info', `Click ${i}`);
    }
    expect(lenser.getBreadcrumbs()).toHaveLength(25);
    expect(lenser.getBreadcrumbs()[0].message).toBe('Click 5');

    lenser.captureException(new TypeError('Broken widget'));
    const payload = lenser.drainPayload() as {
      exceptions?: { exceptionType: string; message: string; breadcrumbsJson: string }[];
    } | null;
    expect(payload?.exceptions).toHaveLength(1);
    expect(payload?.exceptions?.[0].exceptionType).toBe('TypeError');
    expect(payload?.exceptions?.[0].breadcrumbsJson).toContain('Click 29');
  });
});
