import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  ApplicationReleaseDto,
  EndpointPerformanceDto,
  GlobalSearchResultDto,
  InboundRequestDetailDto,
  InboundRequestSummaryDto,
  LogEntryDto,
  ObservabilityOverviewDto,
  TelemetryTimeSeriesDto,
  TraceSummaryDto,
  TraceWaterfallDto,
} from '../../models/observability.models';
import { PagedResultDto } from '../../models/pagination.models';

export interface RequestSearchParams {
  applicationId?: string | null;
  applicationIds?: readonly string[] | null;
  environment?: number | null;
  from?: string | null;
  to?: string | null;
  statusGroup?: string | null;
  method?: string | null;
  clientIp?: string | null;
  threatOnly?: boolean;
  search?: string | null;
  page?: number;
  pageSize?: number;
}

export interface LogSearchParams {
  applicationId?: string | null;
  applicationIds?: readonly string[] | null;
  environment?: number | null;
  from?: string | null;
  to?: string | null;
  minLevel?: number | null;
  sourceRole?: number | null;
  traceId?: string | null;
  search?: string | null;
  page?: number;
  pageSize?: number;
}

export interface TraceSearchParams {
  applicationId?: string | null;
  applicationIds?: readonly string[] | null;
  environment?: number | null;
  from?: string | null;
  to?: string | null;
  errorsOnly?: boolean;
  minDurationMs?: number | null;
  search?: string | null;
  page?: number;
  pageSize?: number;
}

export interface EndpointLeaderboardParams {
  applicationId?: string | null;
  applicationIds?: readonly string[] | null;
  environment?: number | null;
  from?: string | null;
  to?: string | null;
  search?: string | null;
  sortBy?: 'impact' | 'p95' | 'errors' | 'volume' | string | null;
  page?: number;
  pageSize?: number;
}

@Service()
export class TelemetryService {
  private readonly http = inject(HttpClient);

  getOverview(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    environment?: number | null;
    from?: string | null;
    to?: string | null;
    windowMinutes?: number | null;
  }): Observable<ObservabilityOverviewDto> {
    const params = this.buildParams(filters ?? {});
    return this.http.get<ObservabilityOverviewDto>(apiUrl('/telemetry/overview'), { params });
  }

  searchRequests(
    filters: RequestSearchParams,
  ): Observable<PagedResultDto<InboundRequestSummaryDto>> {
    const params = this.buildParams(filters);
    return this.http.get<PagedResultDto<InboundRequestSummaryDto>>(apiUrl('/telemetry/requests'), {
      params,
    });
  }

  getRequestById(id: string): Observable<InboundRequestDetailDto> {
    return this.http.get<InboundRequestDetailDto>(apiUrl(`/telemetry/requests/${id}`));
  }

  searchLogs(filters: LogSearchParams): Observable<PagedResultDto<LogEntryDto>> {
    const params = this.buildParams(filters);
    return this.http.get<PagedResultDto<LogEntryDto>>(apiUrl('/telemetry/logs'), { params });
  }

  searchTraces(filters: TraceSearchParams): Observable<PagedResultDto<TraceSummaryDto>> {
    const params = this.buildParams(filters);
    return this.http.get<PagedResultDto<TraceSummaryDto>>(apiUrl('/telemetry/traces'), { params });
  }

  getTraceWaterfall(traceId: string): Observable<TraceWaterfallDto> {
    return this.http.get<TraceWaterfallDto>(
      apiUrl(`/telemetry/traces/${encodeURIComponent(traceId)}`),
    );
  }

  getTimeSeries(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    windowMinutes?: number | null;
    bucketMinutes?: number | null;
    environment?: number | null;
    from?: string | null;
    to?: string | null;
  }): Observable<TelemetryTimeSeriesDto> {
    const params = this.buildParams(filters ?? {});
    return this.http.get<TelemetryTimeSeriesDto>(apiUrl('/telemetry/timeseries'), { params });
  }

  getEndpointLeaderboard(
    filters: EndpointLeaderboardParams = {},
  ): Observable<PagedResultDto<EndpointPerformanceDto>> {
    const params = this.buildParams(filters);
    return this.http.get<PagedResultDto<EndpointPerformanceDto>>(apiUrl('/telemetry/endpoints'), {
      params,
    });
  }

  getReleases(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    environment?: number | null;
    from?: string | null;
    to?: string | null;
    windowMinutes?: number | null;
  }): Observable<ApplicationReleaseDto[]> {
    const params = this.buildParams(filters ?? {});
    return this.http.get<ApplicationReleaseDto[]>(apiUrl('/telemetry/releases'), { params });
  }

  globalSearch(q: string, limit = 20): Observable<GlobalSearchResultDto> {
    const params = this.buildParams({ q, limit });
    return this.http.get<GlobalSearchResultDto>(apiUrl('/telemetry/search'), { params });
  }

  private buildParams(obj: object): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(obj)) {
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
    return params;
  }
}
