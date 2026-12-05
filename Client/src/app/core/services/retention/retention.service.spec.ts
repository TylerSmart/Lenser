import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { RetentionService } from './retention.service';

describe('RetentionService', () => {
  let service: RetentionService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), RetentionService],
    });
    service = TestBed.inject(RetentionService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('inspects storage and triggers purge', async () => {
    const inspectPromise = firstValueFrom(service.getStorageInspection());
    const inspectReq = httpMock.expectOne('/api/retention');
    expect(inspectReq.request.method).toBe('GET');
    inspectReq.flush({ totalTelemetryRows: 10, totalExpiredRows: 2 });
    await expect(inspectPromise).resolves.toEqual(expect.objectContaining({ totalExpiredRows: 2 }));

    const purgePromise = firstValueFrom(service.purgeExpired());
    const purgeReq = httpMock.expectOne('/api/retention/purge');
    expect(purgeReq.request.method).toBe('POST');
    purgeReq.flush({ totalDeleted: 2 });
    await expect(purgePromise).resolves.toEqual(expect.objectContaining({ totalDeleted: 2 }));
  });
});
