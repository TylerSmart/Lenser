import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { NotificationChannelService } from './notification-channel.service';

describe('NotificationChannelService', () => {
  let service: NotificationChannelService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), NotificationChannelService],
    });
    service = TestBed.inject(NotificationChannelService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('manages notification channels, sends test notifications, and loads delivery logs', async () => {
    const testPromise = firstValueFrom(service.sendTestNotification('ch-1'));
    const testReq = httpMock.expectOne('/api/notifications/channels/ch-1/test');
    expect(testReq.request.method).toBe('POST');
    testReq.flush({ channelsTargeted: 1, successCount: 1, failureCount: 0 });
    await expect(testPromise).resolves.toEqual(expect.objectContaining({ successCount: 1 }));

    const logsPromise = firstValueFrom(service.getDeliveryLogs('ch-1', 25));
    const logsReq = httpMock.expectOne('/api/notifications/deliveries?limit=25&channelId=ch-1');
    expect(logsReq.request.method).toBe('GET');
    logsReq.flush([]);
    await expect(logsPromise).resolves.toEqual([]);
  });
});
