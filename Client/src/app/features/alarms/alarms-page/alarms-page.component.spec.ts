import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AccountService } from '../../../core/services/account/account.service';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationChannelService } from '../../../core/services/notification-channel/notification-channel.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { PushNotificationService } from '../../../core/services/push-notification/push-notification.service';
import { AlarmsPageComponent } from './alarms-page.component';

describe('AlarmsPageComponent', () => {
  let fixture: ComponentFixture<AlarmsPageComponent>;
  let excludeSpy: ReturnType<typeof vi.fn>;
  let deleteSilenceSpy: ReturnType<typeof vi.fn>;
  let mockDialog: { open: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    deleteSilenceSpy = vi.fn().mockReturnValue(of(void 0));
    mockDialog = { open: vi.fn().mockReturnValue({ afterClosed: () => of(true) }) };
    excludeSpy = vi.fn().mockReturnValue(
      of({
        incident: { id: 'inc-2', status: 2 },
        rule: { id: 'rule-4', name: 'High P95 Endpoint Latency (ms)' },
        excludedEndpoint: '/v1/chat/completions',
      }),
    );
    await TestBed.configureTestingModule({
      imports: [AlarmsPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { queryParamMap: of(convertToParamMap({})) },
        },
        {
          provide: AlarmService,
          useValue: {
            searchIncidents: vi.fn().mockReturnValue(
              of({
                items: [
                  {
                    id: 'inc-1',
                    alarmRuleId: 'rule-1',
                    ruleName: 'HTTP 5xx Error Spike',
                    ruleType: 2,
                    applicationId: 'app-1',
                    applicationName: 'Orders',
                    hostNodeId: null,
                    hostName: null,
                    deduplicationKey: '5xx:app-1',
                    status: 0,
                    severity: 2,
                    title: 'HTTP 5xx spike in Orders',
                    summary: '8 errors observed',
                    evidenceJson: null,
                    triggeredAt: '2026-12-05T10:00:00Z',
                    acknowledgedAt: null,
                    acknowledgedByUserId: null,
                    resolvedAt: null,
                  },
                  {
                    id: 'inc-2',
                    alarmRuleId: 'rule-4',
                    ruleName: 'High P95 Endpoint Latency (ms)',
                    ruleType: 4,
                    applicationId: 'app-2',
                    applicationName: 'Local LLM',
                    hostNodeId: null,
                    hostName: null,
                    deduplicationKey: 'p95:app-2:/v1/chat/completions',
                    status: 0,
                    severity: 1,
                    title: 'High P95 latency on /v1/chat/completions',
                    summary: 'P95 latency reached 8500 ms across 1 request(s).',
                    evidenceJson: null,
                    triggeredAt: '2026-12-05T10:05:00Z',
                    acknowledgedAt: null,
                    acknowledgedByUserId: null,
                    resolvedAt: null,
                  },
                ],
                totalCount: 2,
                page: 1,
                pageSize: 50,
              }),
            ),
            getRules: vi.fn().mockReturnValue(of([])),
            acknowledgeIncident: vi.fn().mockReturnValue(of({ id: 'inc-1', status: 1 })),
            resolveIncident: vi.fn().mockReturnValue(of({ id: 'inc-1', status: 2 })),
            excludeIncidentEndpoint: excludeSpy,
            deleteSilence: deleteSilenceSpy,
            evaluateRules: vi
              .fn()
              .mockReturnValue(of({ rulesEvaluated: 7, incidentsTriggered: 1 })),
          },
        },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
            hasRole: () => true,
          },
        },
        {
          provide: NotificationChannelService,
          useValue: {
            getChannels: vi.fn().mockReturnValue(of([])),
            getDeliveryLogs: vi.fn().mockReturnValue(of([])),
          },
        },
        {
          provide: ObservabilityContextService,
          useValue: {
            applications: signal([]),
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
          },
        },
        {
          provide: AccountService,
          useValue: { openAccountSettingsDialog: vi.fn() },
        },
        {
          provide: PushNotificationService,
          useValue: {
            isSupported: signal(true),
            permission: signal('default'),
            isCurrentDeviceSubscribed: signal(false),
            subscriptions: signal([]),
            loadState: vi.fn().mockResolvedValue(undefined),
          },
        },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AlarmsPageComponent);
    fixture.detectChanges();
  });

  it('renders triggered incidents with acknowledge and resolve actions', () => {
    expect(fixture.nativeElement.textContent).toContain('HTTP 5xx spike in Orders');
    expect(fixture.nativeElement.textContent).toContain('Acknowledge');
    expect(fixture.nativeElement.textContent).toContain('Resolve');
    expect(fixture.nativeElement.querySelector('table[mat-table]')).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="incidents-paginator"]'),
    ).not.toBeNull();
  });

  it('renders Exclude Endpoint button on legacy p95 latency incidents and calls excludeIncidentEndpoint', () => {
    const excludeBtns = fixture.nativeElement.querySelectorAll(
      '[data-testid="exclude-endpoint-btn"]',
    ) as NodeListOf<HTMLButtonElement>;
    expect(excludeBtns.length).toBe(1);

    excludeBtns[0].click();
    expect(excludeSpy).toHaveBeenCalledWith('inc-2');
  });

  it('confirms before deleting a silence window and aborts when cancelled', () => {
    const silence = {
      id: 'sil-1',
      name: 'Maintenance',
      applicationId: null,
      applicationName: null,
      hostNodeId: null,
      hostName: null,
      alarmRuleId: null,
      alarmRuleName: null,
      reason: null,
      startsAt: '2026-12-05T10:00:00Z',
      endsAt: '2026-12-05T11:00:00Z',
      createdAt: '2026-12-05T10:00:00Z',
      isActive: true,
    };

    mockDialog.open.mockReturnValueOnce({ afterClosed: () => of(false) });
    fixture.componentInstance.deleteSilence(silence);
    expect(mockDialog.open).toHaveBeenCalled();
    expect(deleteSilenceSpy).not.toHaveBeenCalled();

    mockDialog.open.mockReturnValueOnce({ afterClosed: () => of(true) });
    fixture.componentInstance.deleteSilence(silence);
    expect(deleteSilenceSpy).toHaveBeenCalledWith('sil-1');
  });
});
