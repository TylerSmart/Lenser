import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  AssignPhysicalHostRequest,
  AssignPhysicalHostResultDto,
  HostNodeDetailDto,
  HostNodeSummaryDto,
  HostPruneResultDto,
} from '../../models/observability.models';

@Service()
export class HostService {
  private readonly http = inject(HttpClient);

  getHosts(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    role?: number | null;
    onlineOnly?: boolean;
  }): Observable<readonly HostNodeSummaryDto[]> {
    let params = new HttpParams();
    if (filters?.applicationId) {
      params = params.set('applicationId', filters.applicationId);
    }
    for (const id of filters?.applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    if (filters?.role !== null && filters?.role !== undefined) {
      params = params.set('role', String(filters.role));
    }
    if (filters?.onlineOnly) {
      params = params.set('onlineOnly', 'true');
    }
    return this.http.get<readonly HostNodeSummaryDto[]>(apiUrl('/hosts'), { params });
  }

  getHostDetail(
    id: string,
    windowMinutes = 60,
    bucketMinutes: number | null = null,
  ): Observable<HostNodeDetailDto> {
    let params = new HttpParams().set('windowMinutes', String(windowMinutes));
    if (bucketMinutes !== null && bucketMinutes > 0) {
      params = params.set('bucketMinutes', String(bucketMinutes));
    }
    return this.http.get<HostNodeDetailDto>(apiUrl(`/hosts/${id}`), { params });
  }

  deleteHost(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/hosts/${id}`));
  }

  pruneOfflineHosts(
    applicationId?: string | null,
    applicationIds?: readonly string[] | null,
  ): Observable<HostPruneResultDto> {
    let params = new HttpParams();
    if (applicationId) {
      params = params.set('applicationId', applicationId);
    }
    for (const id of applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    return this.http.post<HostPruneResultDto>(apiUrl('/hosts/prune-offline'), {}, { params });
  }

  assignPhysicalHost(request: AssignPhysicalHostRequest): Observable<AssignPhysicalHostResultDto> {
    return this.http.put<AssignPhysicalHostResultDto>(apiUrl('/hosts/physical-host'), request);
  }
}
