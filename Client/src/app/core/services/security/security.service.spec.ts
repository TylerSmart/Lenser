import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { SecurityService } from './security.service';

describe('SecurityService', () => {
  let service: SecurityService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), SecurityService],
    });
    service = TestBed.inject(SecurityService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches security radar overview', async () => {
    const promise = firstValueFrom(service.getRadarOverview({ windowMinutes: 1440 }));
    const req = httpMock.expectOne('/api/security/radar?windowMinutes=1440');
    expect(req.request.method).toBe('GET');
    req.flush({ totalThreatEvents: 4 });
    await expect(promise).resolves.toEqual(expect.objectContaining({ totalThreatEvents: 4 }));
  });
});
