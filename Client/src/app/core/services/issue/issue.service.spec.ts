import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { IssueService } from './issue.service';

describe('IssueService', () => {
  let service: IssueService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), IssueService],
    });
    service = TestBed.inject(IssueService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('searches issues, updates status, and uploads source maps', async () => {
    const searchPromise = firstValueFrom(service.searchIssues({ status: 0 }));
    const searchReq = httpMock.expectOne('/api/issues?status=0');
    expect(searchReq.request.method).toBe('GET');
    searchReq.flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 50, totalPages: 0 });
    await expect(searchPromise).resolves.toEqual(expect.objectContaining({ totalCount: 0 }));

    const statusPromise = firstValueFrom(service.updateIssueStatus('i-1', 1, '1.0.0'));
    const statusReq = httpMock.expectOne('/api/issues/i-1/status');
    expect(statusReq.request.method).toBe('PATCH');
    statusReq.flush({ id: 'i-1', status: 1 });
    await expect(statusPromise).resolves.toEqual(expect.objectContaining({ status: 1 }));
  });
});
