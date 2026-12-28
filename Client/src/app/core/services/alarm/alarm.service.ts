import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  AlarmEvaluationSummaryDto,
  AlarmIncidentDto,
  AlarmRuleDto,
  AlarmSilenceWindowDto,
  BulkIncidentActionRequest,
  BulkIncidentActionResultDto,
  CreateAlarmSilenceWindowRequest,
  ExcludeIncidentEndpointResultDto,
  SaveAlarmRuleRequest,
} from '../../models/observability.models';
import { PagedResultDto } from '../../models/pagination.models';

@Service()
export class AlarmService {
  private readonly http = inject(HttpClient);

  getRules(
    applicationId?: string | null,
    applicationIds?: readonly string[] | null,
  ): Observable<readonly AlarmRuleDto[]> {
    let params = new HttpParams();
    if (applicationId) {
      params = params.set('applicationId', applicationId);
    }
    for (const id of applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    return this.http.get<readonly AlarmRuleDto[]>(apiUrl('/alarms/rules'), { params });
  }

  createRule(request: SaveAlarmRuleRequest): Observable<AlarmRuleDto> {
    return this.http.post<AlarmRuleDto>(apiUrl('/alarms/rules'), request);
  }

  updateRule(id: string, request: SaveAlarmRuleRequest): Observable<AlarmRuleDto> {
    return this.http.put<AlarmRuleDto>(apiUrl(`/alarms/rules/${id}`), request);
  }

  deleteRule(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/alarms/rules/${id}`));
  }

  searchIncidents(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    status?: number | null;
    severity?: number | null;
    page?: number;
    pageSize?: number;
  }): Observable<PagedResultDto<AlarmIncidentDto>> {
    let params = new HttpParams();
    if (filters?.applicationId) params = params.set('applicationId', filters.applicationId);
    for (const id of filters?.applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    if (filters?.status !== null && filters?.status !== undefined) {
      params = params.set('status', String(filters.status));
    }
    if (filters?.severity !== null && filters?.severity !== undefined) {
      params = params.set('severity', String(filters.severity));
    }
    if (filters?.page) params = params.set('page', String(filters.page));
    if (filters?.pageSize) params = params.set('pageSize', String(filters.pageSize));
    return this.http.get<PagedResultDto<AlarmIncidentDto>>(apiUrl('/alarms/incidents'), { params });
  }

  acknowledgeIncident(id: string): Observable<AlarmIncidentDto> {
    return this.http.post<AlarmIncidentDto>(apiUrl(`/alarms/incidents/${id}/acknowledge`), {});
  }

  resolveIncident(id: string): Observable<AlarmIncidentDto> {
    return this.http.post<AlarmIncidentDto>(apiUrl(`/alarms/incidents/${id}/resolve`), {});
  }

  excludeIncidentEndpoint(id: string): Observable<ExcludeIncidentEndpointResultDto> {
    return this.http.post<ExcludeIncidentEndpointResultDto>(
      apiUrl(`/alarms/incidents/${id}/exclude-endpoint`),
      {},
    );
  }

  bulkAcknowledgeIncidents(
    request: BulkIncidentActionRequest,
  ): Observable<BulkIncidentActionResultDto> {
    return this.http.post<BulkIncidentActionResultDto>(
      apiUrl('/alarms/incidents/bulk-acknowledge'),
      request,
    );
  }

  bulkResolveIncidents(
    request: BulkIncidentActionRequest,
  ): Observable<BulkIncidentActionResultDto> {
    return this.http.post<BulkIncidentActionResultDto>(
      apiUrl('/alarms/incidents/bulk-resolve'),
      request,
    );
  }

  evaluateRules(): Observable<AlarmEvaluationSummaryDto> {
    return this.http.post<AlarmEvaluationSummaryDto>(apiUrl('/alarms/evaluate'), {});
  }

  getSilences(activeOnly = false): Observable<readonly AlarmSilenceWindowDto[]> {
    const params = activeOnly ? new HttpParams().set('activeOnly', 'true') : undefined;
    return this.http.get<readonly AlarmSilenceWindowDto[]>(apiUrl('/alarms/silences'), { params });
  }

  createSilence(request: CreateAlarmSilenceWindowRequest): Observable<AlarmSilenceWindowDto> {
    return this.http.post<AlarmSilenceWindowDto>(apiUrl('/alarms/silences'), request);
  }

  deleteSilence(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/alarms/silences/${id}`));
  }
}
