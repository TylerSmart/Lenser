import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  BulkIssueStatusResultDto,
  BulkUpdateIssueStatusRequest,
  ExceptionIssueDetailDto,
  ExceptionIssueSummaryDto,
  SourceMapArtifactDto,
  UploadSourceMapRequest,
} from '../../models/observability.models';
import { PagedResultDto } from '../../models/pagination.models';

export interface IssueSearchParams {
  applicationId?: string | null;
  applicationIds?: readonly string[] | null;
  environment?: number | null;
  status?: number | null;
  sourceRole?: number | null;
  sortBy?: 'lastSeen' | 'firstSeen' | 'occurrences' | string | null;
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
      if (Array.isArray(value)) {
        for (const item of value) {
          if (item !== null && item !== undefined && item !== '') {
            params = params.append(key, String(item));
          }
        }
      } else if (value !== null && value !== undefined && value !== '') {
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

  bulkUpdateStatus(request: BulkUpdateIssueStatusRequest): Observable<BulkIssueStatusResultDto> {
    return this.http.post<BulkIssueStatusResultDto>(apiUrl('/issues/bulk-status'), request);
  }

  getSourceMaps(
    applicationId?: string | null,
    applicationIds?: readonly string[] | null,
  ): Observable<SourceMapArtifactDto[]> {
    let params = new HttpParams();
    if (applicationId) {
      params = params.set('applicationId', applicationId);
    }
    for (const id of applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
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
