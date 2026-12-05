import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { TelemetryService } from './telemetry.service';

describe('TelemetryService', () => {
  let service: TelemetryService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), TelemetryService],
    });
    service = TestBed.inject(TelemetryService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches overview and trace waterfall', async () => {
    const overviewPromise = firstValueFrom(service.getOverview({ applicationId: 'app-1' }));
    const overviewReq = httpMock.expectOne('/api/telemetry/overview?applicationId=app-1');
    expect(overviewReq.request.method).toBe('GET');
    overviewReq.flush({ totalApplications: 1 });
    await expect(overviewPromise).resolves.toEqual(
      expect.objectContaining({ totalApplications: 1 }),
    );

    const tracePromise = firstValueFrom(service.getTraceWaterfall('abc123'));
    const traceReq = httpMock.expectOne('/api/telemetry/traces/abc123');
    expect(traceReq.request.method).toBe('GET');
    traceReq.flush({ traceId: 'abc123', nodes: [], logs: [] });
    await expect(tracePromise).resolves.toEqual(expect.objectContaining({ traceId: 'abc123' }));
  });
});
