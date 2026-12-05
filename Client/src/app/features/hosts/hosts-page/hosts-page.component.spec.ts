import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { HostService } from '../../../core/services/host/host.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { HostsPageComponent } from './hosts-page.component';

describe('HostsPageComponent', () => {
  let fixture: ComponentFixture<HostsPageComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HostsPageComponent],
      providers: [
        provideRouter([]),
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
          provide: ObservabilityContextService,
          useValue: { selectedApplicationId: signal<string | null>(null) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HostsPageComponent);
    fixture.detectChanges();
  });

  it('renders host nodes with GPU badges', () => {
    expect(fixture.nativeElement.textContent).toContain('gpu-ollama-box');
    expect(fixture.nativeElement.textContent).toContain('2 GPU');
  });
});
