import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  SaveSyntheticMonitorRequest,
  SyntheticCheckPointDto,
  SyntheticMonitorDetailDto,
  SyntheticMonitorSummaryDto,
} from '../../models/observability.models';

@Service()
export class SyntheticsService {
  private readonly http = inject(HttpClient);

  getMonitors(
    applicationId?: string | null,
    applicationIds?: readonly string[] | null,
  ): Observable<SyntheticMonitorSummaryDto[]> {
    let params = new HttpParams();
    if (applicationId) {
      params = params.set('applicationId', applicationId);
    }
    for (const id of applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    return this.http.get<SyntheticMonitorSummaryDto[]>(apiUrl('/synthetics'), { params });
  }

  getMonitorDetail(id: string, historyHours = 24): Observable<SyntheticMonitorDetailDto> {
    const params = new HttpParams().set('historyHours', String(historyHours));
    return this.http.get<SyntheticMonitorDetailDto>(apiUrl(`/synthetics/${id}`), { params });
  }

  createMonitor(request: SaveSyntheticMonitorRequest): Observable<SyntheticMonitorSummaryDto> {
    return this.http.post<SyntheticMonitorSummaryDto>(apiUrl('/synthetics'), request);
  }

  updateMonitor(
    id: string,
    request: SaveSyntheticMonitorRequest,
  ): Observable<SyntheticMonitorSummaryDto> {
    return this.http.put<SyntheticMonitorSummaryDto>(apiUrl(`/synthetics/${id}`), request);
  }

  deleteMonitor(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/synthetics/${id}`));
  }

  runCheck(id: string): Observable<SyntheticCheckPointDto> {
    return this.http.post<SyntheticCheckPointDto>(apiUrl(`/synthetics/${id}/check`), {});
  }
}
