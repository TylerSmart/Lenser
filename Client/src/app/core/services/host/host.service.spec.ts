import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { HostService } from './host.service';

describe('HostService', () => {
  let service: HostService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), HostService],
    });
    service = TestBed.inject(HostService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('lists, inspects, and deletes host nodes', async () => {
    const listPromise = firstValueFrom(service.getHosts({ role: 1, onlineOnly: true }));
    const listReq = httpMock.expectOne('/api/hosts?role=1&onlineOnly=true');
    expect(listReq.request.method).toBe('GET');
    listReq.flush([]);
    await expect(listPromise).resolves.toEqual([]);

    const detailPromise = firstValueFrom(service.getHostDetail('host-1', 120));
    const detailReq = httpMock.expectOne('/api/hosts/host-1?windowMinutes=120');
    expect(detailReq.request.method).toBe('GET');
    detailReq.flush({ summary: { id: 'host-1' }, gpus: [], recentMetrics: [] });
    await expect(detailPromise).resolves.toEqual(
      expect.objectContaining({ summary: expect.objectContaining({ id: 'host-1' }) }),
    );

    const delPromise = firstValueFrom(service.deleteHost('host-1'));
    const delReq = httpMock.expectOne('/api/hosts/host-1');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null);
    await expect(delPromise).resolves.toBeNull();
  });
});
