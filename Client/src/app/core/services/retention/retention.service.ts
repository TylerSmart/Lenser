import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  RetentionPurgeResultDto,
  RetentionSettingsDto,
  StorageInspectionDto,
  UpdateRetentionSettingsRequest,
} from '../../models/observability.models';

@Service()
export class RetentionService {
  private readonly http = inject(HttpClient);

  getStorageInspection(): Observable<StorageInspectionDto> {
    return this.http.get<StorageInspectionDto>(apiUrl('/retention'));
  }

  updateGlobalSettings(request: UpdateRetentionSettingsRequest): Observable<RetentionSettingsDto> {
    return this.http.put<RetentionSettingsDto>(apiUrl('/retention'), request);
  }

  purgeExpired(): Observable<RetentionPurgeResultDto> {
    return this.http.post<RetentionPurgeResultDto>(apiUrl('/retention/purge'), {});
  }
}
