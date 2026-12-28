import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SyntheticsService } from './synthetics.service';

describe('SyntheticsService', () => {
  it('calls /synthetics endpoints cleanly', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), SyntheticsService],
    });

    const service = TestBed.inject(SyntheticsService);
    const httpMock = TestBed.inject(HttpTestingController);

    service.getMonitors(null, ['a-1']).subscribe();
    const listReq = httpMock.expectOne((r) => r.url.endsWith('/api/synthetics'));
    expect(listReq.request.method).toBe('GET');
    expect(listReq.request.params.getAll('applicationIds')).toEqual(['a-1']);
    listReq.flush([]);

    service.runCheck('m-1').subscribe();
    const checkReq = httpMock.expectOne((r) => r.url.endsWith('/api/synthetics/m-1/check'));
    expect(checkReq.request.method).toBe('POST');
    checkReq.flush({});

    httpMock.verify();
  });
});
