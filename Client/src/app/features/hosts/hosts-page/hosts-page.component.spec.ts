import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { LiveHostMetricUpdateDto } from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { HostsPageComponent } from './hosts-page.component';

describe('HostsPageComponent', () => {
  let fixture: ComponentFixture<HostsPageComponent>;
  let hostMetricSubject: Subject<LiveHostMetricUpdateDto>;

  beforeEach(async () => {
    hostMetricSubject = new Subject<LiveHostMetricUpdateDto>();

    await TestBed.configureTestingModule({
      imports: [HostsPageComponent],
      providers: [
        provideRouter([]),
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
          provide: HostService,
          useValue: {
            getHosts: vi.fn().mockReturnValue(
              of([
                {
                  id: 'host-1',
                  applicationId: 'app-1',
                  applicationName: 'Lenser',
                  hostName: 'gpu-ollama-box',
                  instanceId: 'agent-1',
                  role: 1,
                  osDescription: 'Ubuntu 24.04',
                  architecture: 'X64',
                  cpuModel: 'AMD Ryzen 9',
                  logicalCores: 16,
                  totalMemoryMb: 65536,
                  sdkVersion: 'lenser-agent/0.1.0',
                  lastHeartbeatAt: '2026-12-05T10:00:00Z',
                  isOnline: true,
                  cpuPercent: 34.5,
                  ramPercent: 52.1,
                  diskUsedPercent: 40.0,
                  gpuCount: 2,
                  maxGpuUtilizationPercent: 85.0,
                  maxGpuVramPercent: 60.0,
                },
              ]),
            ),
          },
        },
        {
          provide: LiveTailService,
          useValue: {
            connectionState: signal<'Connected'>('Connected'),
            connect: vi.fn().mockResolvedValue(undefined),
            hostMetric$: hostMetricSubject.asObservable(),
          },
        },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HostsPageComponent);
    fixture.detectChanges();
  });

  it('renders host nodes with GPU badges and updates metrics live via SignalR', () => {
    expect(fixture.nativeElement.textContent).toContain('gpu-ollama-box');
    expect(fixture.nativeElement.textContent).toContain('2 GPU');
    expect(fixture.nativeElement.textContent).toContain('Live');

    hostMetricSubject.next({
      summary: {
        id: 'host-1',
        applicationId: 'app-1',
        applicationName: 'Lenser',
        hostName: 'gpu-ollama-box',
        instanceId: 'agent-1',
        role: 1,
        osDescription: 'Ubuntu 24.04',
        architecture: 'X64',
        cpuModel: 'AMD Ryzen 9',
        logicalCores: 16,
        totalMemoryMb: 65536,
        sdkVersion: 'lenser-agent/0.1.0',
        lastHeartbeatAt: '2026-12-05T10:00:10Z',
        isOnline: true,
        cpuPercent: 79.4,
        ramPercent: 64.2,
        diskUsedPercent: 40.0,
        gpuCount: 2,
        maxGpuUtilizationPercent: 95.0,
        maxGpuVramPercent: 72.0,
      },
      point: {
        timestamp: '2026-12-05T10:00:10Z',
        cpuPercent: 79.4,
        processCpuPercent: 21.0,
        ramUsedMb: 42000,
        ramTotalMb: 65536,
        ramPercent: 64.2,
        containerMemoryLimitMb: null,
        containerCpuLimitCores: null,
        gcHeapMb: null,
        threadPoolQueueLength: null,
        diskUsedPercent: 40.0,
        gpus: [],
      },
      gen0Collections: null,
      gen1Collections: null,
      gen2Collections: null,
      gpus: [],
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('79.4%');
    expect(fixture.nativeElement.textContent).toContain('64.2%');
  });
});
