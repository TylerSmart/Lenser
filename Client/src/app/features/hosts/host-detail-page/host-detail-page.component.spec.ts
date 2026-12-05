import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { HostService } from '../../../core/services/host/host.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { HostDetailPageComponent } from './host-detail-page.component';

describe('HostDetailPageComponent', () => {
  let fixture: ComponentFixture<HostDetailPageComponent>;

  beforeEach(async () => {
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
                recentMetrics: [],
              }),
            ),
            deleteHost: vi.fn().mockReturnValue(of(undefined)),
          },
        },
        {
          provide: ObservabilityContextService,
          useValue: { getWindowMinutes: () => 60, selectedApplicationId: signal(null) },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HostDetailPageComponent);
    fixture.detectChanges();
  });

  it('renders host metadata and multi-GPU device cards', () => {
    expect(fixture.nativeElement.textContent).toContain('gpu-ollama-box');
    expect(fixture.nativeElement.textContent).toContain('NVIDIA RTX 4090');
    expect(fixture.nativeElement.textContent).toContain('340 W');
  });
});
