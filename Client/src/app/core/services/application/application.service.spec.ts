import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ApplicationService } from './application.service';

describe('ApplicationService', () => {
  let service: ApplicationService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), ApplicationService],
    });
    service = TestBed.inject(ApplicationService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('lists applications and creates an ingestion key', async () => {
    const appsPromise = firstValueFrom(service.getApplications());
    const appsReq = httpMock.expectOne('/api/applications');
    expect(appsReq.request.method).toBe('GET');
    appsReq.flush([]);
    await expect(appsPromise).resolves.toEqual([]);

    const keyPromise = firstValueFrom(
      service.createIngestionKey('app-1', {
        name: 'Primary',
        keyType: 0,
        rateLimitRps: 200,
      }),
    );
    const keyReq = httpMock.expectOne('/api/applications/app-1/keys');
    expect(keyReq.request.method).toBe('POST');
    keyReq.flush({
      key: {
        id: 'k-1',
        applicationId: 'app-1',
        name: 'Primary',
        keyType: 0,
        keyPrefix: 'lns_in_1234',
        allowedOrigins: null,
        rateLimitRps: 200,
        revokedAt: null,
        lastUsedAt: null,
        createdAt: '2026-12-05T00:00:00Z',
      },
      plaintextKey: 'lns_in_secret',
    });

    const created = await keyPromise;
    expect(created.plaintextKey).toBe('lns_in_secret');
  });
});
