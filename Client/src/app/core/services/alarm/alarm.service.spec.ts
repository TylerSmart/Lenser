import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AlarmService } from './alarm.service';

describe('AlarmService', () => {
  let service: AlarmService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), AlarmService],
    });
    service = TestBed.inject(AlarmService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('lists rules, evaluates alarms, and acknowledges incidents', async () => {
    const rulesPromise = firstValueFrom(service.getRules());
    const rulesReq = httpMock.expectOne('/api/alarms/rules');
    expect(rulesReq.request.method).toBe('GET');
    rulesReq.flush([]);
    await expect(rulesPromise).resolves.toEqual([]);

    const evalPromise = firstValueFrom(service.evaluateRules());
    const evalReq = httpMock.expectOne('/api/alarms/evaluate');
    expect(evalReq.request.method).toBe('POST');
    evalReq.flush({ rulesEvaluated: 7, incidentsTriggered: 1 });
    await expect(evalPromise).resolves.toEqual(expect.objectContaining({ rulesEvaluated: 7 }));

    const ackPromise = firstValueFrom(service.acknowledgeIncident('inc-1'));
    const ackReq = httpMock.expectOne('/api/alarms/incidents/inc-1/acknowledge');
    expect(ackReq.request.method).toBe('POST');
    ackReq.flush({ id: 'inc-1', status: 1 });
    await expect(ackPromise).resolves.toEqual(expect.objectContaining({ status: 1 }));
  });
});
