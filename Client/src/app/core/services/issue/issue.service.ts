import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  ExceptionIssueDetailDto,
  ExceptionIssueSummaryDto,
  SourceMapArtifactDto,
  UploadSourceMapRequest,
} from '../../models/observability.models';
import { PagedResultDto } from '../../models/pagination.models';

export interface IssueSearchParams {
  applicationId?: string | null;
  environment?: number | null;
  status?: number | null;
  regressedOnly?: boolean;
  search?: string | null;
  page?: number;
  pageSize?: number;
}

@Service()
export class IssueService {
  private readonly http = inject(HttpClient);

  searchIssues(filters: IssueSearchParams): Observable<PagedResultDto<ExceptionIssueSummaryDto>> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filters)) {
      if (value !== null && value !== undefined && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return this.http.get<PagedResultDto<ExceptionIssueSummaryDto>>(apiUrl('/issues'), { params });
  }

  getIssueDetail(id: string): Observable<ExceptionIssueDetailDto> {
    return this.http.get<ExceptionIssueDetailDto>(apiUrl(`/issues/${id}`));
  }

  updateIssueStatus(
    id: string,
    status: number,
    resolvedInVersion?: string | null,
  ): Observable<ExceptionIssueSummaryDto> {
    return this.http.patch<ExceptionIssueSummaryDto>(apiUrl(`/issues/${id}/status`), {
      status,
      resolvedInVersion: resolvedInVersion ?? null,
    });
  }

  getSourceMaps(applicationId?: string | null): Observable<SourceMapArtifactDto[]> {
    let params = new HttpParams();
    if (applicationId) {
      params = params.set('applicationId', applicationId);
    }
    return this.http.get<SourceMapArtifactDto[]>(apiUrl('/sourcemaps'), { params });
  }

  uploadSourceMap(request: UploadSourceMapRequest): Observable<SourceMapArtifactDto> {
    return this.http.post<SourceMapArtifactDto>(apiUrl('/sourcemaps'), request);
  }

  deleteSourceMap(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/sourcemaps/${id}`));
  }
}
