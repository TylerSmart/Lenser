import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  ApplicationDto,
  CreateApplicationRequest,
  CreateIngestionKeyRequest,
  CreatedIngestionKeyDto,
  IngestionKeyDto,
  TestTelemetryResultDto,
  UpdateApplicationRequest,
} from '../../models/observability.models';

@Service()
export class ApplicationService {
  private readonly http = inject(HttpClient);

  getApplications(environment?: number | null): Observable<ApplicationDto[]> {
    let params = new HttpParams();
    if (environment !== null && environment !== undefined) {
      params = params.set('environment', String(environment));
    }
    return this.http.get<ApplicationDto[]>(apiUrl('/applications'), { params });
  }

  getApplicationById(id: string): Observable<ApplicationDto> {
    return this.http.get<ApplicationDto>(apiUrl(`/applications/${id}`));
  }

  createApplication(request: CreateApplicationRequest): Observable<ApplicationDto> {
    return this.http.post<ApplicationDto>(apiUrl('/applications'), request);
  }

  updateApplication(id: string, request: UpdateApplicationRequest): Observable<ApplicationDto> {
    return this.http.put<ApplicationDto>(apiUrl(`/applications/${id}`), request);
  }

  deleteApplication(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/applications/${id}`));
  }

  getIngestionKeys(applicationId: string): Observable<IngestionKeyDto[]> {
    return this.http.get<IngestionKeyDto[]>(apiUrl(`/applications/${applicationId}/keys`));
  }

  createIngestionKey(
    applicationId: string,
    request: CreateIngestionKeyRequest,
  ): Observable<CreatedIngestionKeyDto> {
    return this.http.post<CreatedIngestionKeyDto>(
      apiUrl(`/applications/${applicationId}/keys`),
      request,
    );
  }

  revokeIngestionKey(applicationId: string, keyId: string): Observable<IngestionKeyDto> {
    return this.http.post<IngestionKeyDto>(
      apiUrl(`/applications/${applicationId}/keys/${keyId}/revoke`),
      {},
    );
  }

  sendTestTelemetry(applicationId: string): Observable<TestTelemetryResultDto> {
    return this.http.post<TestTelemetryResultDto>(
      apiUrl(`/applications/${applicationId}/test-telemetry`),
      {},
    );
  }
}
