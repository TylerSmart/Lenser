import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { SecurityRadarOverviewDto } from '../../models/observability.models';

@Service()
export class SecurityService {
  private readonly http = inject(HttpClient);

  getRadarOverview(filters?: {
    applicationId?: string | null;
    applicationIds?: readonly string[] | null;
    windowMinutes?: number | null;
  }): Observable<SecurityRadarOverviewDto> {
    let params = new HttpParams();
    if (filters?.applicationId) {
      params = params.set('applicationId', filters.applicationId);
    }
    for (const id of filters?.applicationIds ?? []) {
      if (id) {
        params = params.append('applicationIds', id);
      }
    }
    if (filters?.windowMinutes) {
      params = params.set('windowMinutes', String(filters.windowMinutes));
    }
    return this.http.get<SecurityRadarOverviewDto>(apiUrl('/security/radar'), { params });
  }
}
