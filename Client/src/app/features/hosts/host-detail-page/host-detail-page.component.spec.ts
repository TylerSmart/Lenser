import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { LiveHostMetricUpdateDto } from '../../../core/models/observability.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { HostService } from '../../../core/services/host/host.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { HostDetailPageComponent } from './host-detail-page.component';

describe('HostDetailPageComponent', () => {
  let fixture: ComponentFixture<HostDetailPageComponent>;
  let hostMetricSubject: Subject<LiveHostMetricUpdateDto>;

  beforeEach(async () => {
    hostMetricSubject = new Subject<LiveHostMetricUpdateDto>();

    await TestBed.configureTestingModule({
      imports: [HostDetailPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ id: 'host-1' })),
            snapshot: { paramMap: convertToParamMap({ id: 'host-1' }) },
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
          provide: HostService,
          useValue: {
            getHostDetail: vi.fn().mockReturnValue(
              of({
                summary: {
                  id: 'host-1',
                  applicationId: null,
                  applicationName: null,
                  hostName: 'gpu-ollama-box',
                  instanceId: 'agent-1',
                  role: 1,
                  osDescription: 'Ubuntu 24.04',
                  architecture: 'X64',
                  cpuModel: 'Threadripper',
                  logicalCores: 32,
                  totalMemoryMb: 131072,
                  sdkVersion: 'lenser-agent/0.1.0',
                  lastHeartbeatAt: '2026-12-05T10:00:00Z',
                  isOnline: true,
                  cpuPercent: 25,
                  ramPercent: 40,
                  diskUsedPercent: 30,
                  gpuCount: 1,
                  maxGpuUtilizationPercent: 92,
                  maxGpuVramPercent: 75,
                },
                ramUsedMb: 52428,
                containerMemoryLimitMb: null,
                containerCpuLimitCores: null,
                gcHeapMb: null,
                gen0Collections: null,
                gen1Collections: null,
                gen2Collections: null,
                threadPoolQueueLength: null,
                gpus: [
                  {
                    index: 0,
                    name: 'NVIDIA RTX 4090',
                    vendor: 'NVIDIA',
                    utilizationPercent: 92,
                    vramUsedMb: 18432,
                    vramTotalMb: 24576,
                    vramPercent: 75,
                    temperatureC: 68,
                    powerDrawWatts: 340,
                  },
                ],
                recentMetrics: [
                  {
                    timestamp: '2026-12-05T10:00:00Z',
                    cpuPercent: 25,
                    processCpuPercent: null,
                    ramUsedMb: 52428,
                    ramTotalMb: 131072,
                    ramPercent: 40,
                    containerMemoryLimitMb: null,
                    containerCpuLimitCores: null,
                    gcHeapMb: null,
                    threadPoolQueueLength: null,
                    diskUsedPercent: 30,
                    gpus: [],
                  },
                ],
                siblingInstances: [
                  {
                    id: 'host-1',
                    applicationId: null,
                    applicationName: null,
                    hostName: 'gpu-ollama-box',
                    instanceId: 'agent-1',
                    role: 1,
                    osDescription: 'Ubuntu 24.04',
                    architecture: 'X64',
                    cpuModel: 'Threadripper',
                    logicalCores: 32,
                    totalMemoryMb: 131072,
                    sdkVersion: 'lenser-agent/0.1.0',
                    lastHeartbeatAt: '2026-12-05T10:00:00Z',
                    isOnline: true,
                    cpuPercent: 25,
                    ramPercent: 40,
                    diskUsedPercent: 30,
                    gpuCount: 1,
                    maxGpuUtilizationPercent: 92,
                    maxGpuVramPercent: 75,
                    physicalHostName: 'truenas-scale',
                  },
                  {
                    id: 'host-2',
                    applicationId: 'app-2',
                    applicationName: 'Coach',
                    hostName: 'coach-container',
                    instanceId: 'coach:dotnet-api',
                    role: 0,
                    osDescription: 'Ubuntu 24.04',
                    architecture: 'X64',
                    cpuModel: 'Threadripper',
                    logicalCores: 32,
                    totalMemoryMb: 131072,
                    sdkVersion: '1.12.2',
                    lastHeartbeatAt: '2026-12-05T10:00:00Z',
                    isOnline: true,
                    cpuPercent: 25,
                    ramPercent: 40,
                    diskUsedPercent: 30,
                    gpuCount: 0,
                    maxGpuUtilizationPercent: null,
                    maxGpuVramPercent: null,
                    physicalHostName: 'truenas-scale',
                    processCpuPercent: 1.5,
                    gcHeapMb: 44.2,
                  },
                ],
              }),
            ),
            getHosts: vi.fn().mockReturnValue(of([])),
            deleteHost: vi.fn().mockReturnValue(of(undefined)),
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
            getWindowMinutes: () => 60,
            getBucketMinutes: () => null,
            getEffectiveBucketMinutes: () => 1,
            selectedTimeRange: signal('1h'),
            selectedGranularity: signal('auto'),
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal(null),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HostDetailPageComponent);
    fixture.detectChanges();
  });

  it('renders host metadata, GPU cards, charts, and appends live metrics', () => {
    expect(fixture.nativeElement.textContent).toContain('gpu-ollama-box');
    expect(fixture.nativeElement.textContent).toContain('NVIDIA RTX 4090');
    expect(fixture.nativeElement.textContent).toContain('340 W');
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="telemetry-chart-canvas"]').length,
    ).toBe(2);

    hostMetricSubject.next({
      summary: {
        id: 'host-1',
        applicationId: null,
        applicationName: null,
        hostName: 'gpu-ollama-box',
        instanceId: 'agent-1',
        role: 1,
        osDescription: 'Ubuntu 24.04',
        architecture: 'X64',
        cpuModel: 'Threadripper',
        logicalCores: 32,
        totalMemoryMb: 131072,
        sdkVersion: 'lenser-agent/0.1.0',
        lastHeartbeatAt: '2026-12-05T10:00:10Z',
        isOnline: true,
        cpuPercent: 61,
        ramPercent: 50,
        diskUsedPercent: 30,
        gpuCount: 1,
        maxGpuUtilizationPercent: 98,
        maxGpuVramPercent: 80,
      },
      point: {
        timestamp: '2026-12-05T10:00:10Z',
        cpuPercent: 61,
        processCpuPercent: null,
        ramUsedMb: 65536,
        ramTotalMb: 131072,
        ramPercent: 50,
        containerMemoryLimitMb: null,
        containerCpuLimitCores: null,
        gcHeapMb: null,
        threadPoolQueueLength: null,
        diskUsedPercent: 30,
        gpus: [],
      },
      gen0Collections: null,
      gen1Collections: null,
      gen2Collections: null,
      gpus: [
        {
          index: 0,
          name: 'NVIDIA RTX 4090',
          vendor: 'NVIDIA',
          utilizationPercent: 98,
          vramUsedMb: 19660,
          vramTotalMb: 24576,
          vramPercent: 80,
          temperatureC: 72,
          powerDrawWatts: 390,
        },
      ],
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('390 W');
    expect(
      fixture.nativeElement.querySelector('[data-testid="sibling-instances-card"]'),
    ).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Coach');
    expect(fixture.nativeElement.textContent).toContain('GC 44.2 MB');
  });
});
