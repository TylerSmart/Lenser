import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  NotificationChannelDto,
  NotificationDeliveryLogDto,
  NotificationDispatchResultDto,
  SaveNotificationChannelRequest,
} from '../../models/observability.models';

@Service()
export class NotificationChannelService {
  private readonly http = inject(HttpClient);

  getChannels(): Observable<readonly NotificationChannelDto[]> {
    return this.http.get<readonly NotificationChannelDto[]>(apiUrl('/notifications/channels'));
  }

  createChannel(request: SaveNotificationChannelRequest): Observable<NotificationChannelDto> {
    return this.http.post<NotificationChannelDto>(apiUrl('/notifications/channels'), request);
  }

  updateChannel(
    id: string,
    request: SaveNotificationChannelRequest,
  ): Observable<NotificationChannelDto> {
    return this.http.put<NotificationChannelDto>(apiUrl(`/notifications/channels/${id}`), request);
  }

  deleteChannel(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/notifications/channels/${id}`));
  }

  sendTestNotification(id: string): Observable<NotificationDispatchResultDto> {
    return this.http.post<NotificationDispatchResultDto>(
      apiUrl(`/notifications/channels/${id}/test`),
      {},
    );
  }

  sendDigest(
    channelId?: string | null,
    windowHours = 24,
  ): Observable<NotificationDispatchResultDto> {
    return this.http.post<NotificationDispatchResultDto>(apiUrl('/notifications/digest'), {
      channelId: channelId ?? null,
      windowHours,
    });
  }

  getDeliveryLogs(
    channelId?: string | null,
    limit = 50,
  ): Observable<readonly NotificationDeliveryLogDto[]> {
    let params = new HttpParams().set('limit', String(limit));
    if (channelId) {
      params = params.set('channelId', channelId);
    }
    return this.http.get<readonly NotificationDeliveryLogDto[]>(
      apiUrl('/notifications/deliveries'),
      {
        params,
      },
    );
  }
}
