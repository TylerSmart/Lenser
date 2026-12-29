import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { HostService } from '../../../core/services/host/host.service';
import { HostGroupDialogComponent, HostGroupDialogData } from './host-group-dialog.component';

describe('HostGroupDialogComponent', () => {
  let fixture: ComponentFixture<HostGroupDialogComponent>;
  let hostServiceMock: { assignPhysicalHost: ReturnType<typeof vi.fn> };
  let dialogRefMock: { close: ReturnType<typeof vi.fn> };

  const dialogData: HostGroupDialogData = {
    allHosts: [
      {
        id: 'h1',
        applicationId: 'a1',
        applicationName: 'Coach',
        hostName: 'coach-container',
        instanceId: 'coach:dotnet-api',
        role: 0,
        osDescription: 'Ubuntu 24.04',
        architecture: 'X64',
        cpuModel: 'AMD Ryzen 7 5700G',
        logicalCores: 16,
        totalMemoryMb: 64174,
        sdkVersion: '1.12.2',
        lastHeartbeatAt: '2026-12-29T01:00:00Z',
        isOnline: true,
        cpuPercent: 2.3,
        ramPercent: 87.1,
        diskUsedPercent: 10.9,
        gpuCount: 0,
        maxGpuUtilizationPercent: null,
        maxGpuVramPercent: null,
        physicalHostName: null,
      },
      {
        id: 'h2',
        applicationId: 'a2',
        applicationName: 'Slide',
        hostName: 'slide-container',
        instanceId: 'slide:dotnet-api',
        role: 0,
        osDescription: 'Ubuntu 24.04',
        architecture: 'X64',
        cpuModel: 'AMD Ryzen 7 5700G',
        logicalCores: 16,
        totalMemoryMb: 64174,
        sdkVersion: '1.16.1',
        lastHeartbeatAt: '2026-12-29T01:00:00Z',
        isOnline: true,
        cpuPercent: 2.1,
        ramPercent: 87.0,
        diskUsedPercent: 10.9,
        gpuCount: 0,
        maxGpuUtilizationPercent: null,
        maxGpuVramPercent: null,
        physicalHostName: 'truenas-scale',
      },
    ],
    preselectedHostIds: ['h1', 'h2'],
    initialPhysicalHostName: 'truenas-scale',
  };

  beforeEach(async () => {
    hostServiceMock = {
      assignPhysicalHost: vi.fn().mockReturnValue(
        of({
          updatedCount: 2,
          physicalHostName: 'truenas-scale',
        }),
      ),
    };
    dialogRefMock = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [HostGroupDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: dialogData },
        { provide: MatDialogRef, useValue: dialogRefMock },
        { provide: HostService, useValue: hostServiceMock },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HostGroupDialogComponent);
    fixture.detectChanges();
  });

  it('saves physical host assignment and allows ungrouping selected nodes', () => {
    const saveBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '[data-testid="save-host-group-btn"]',
    );
    saveBtn.click();

    expect(hostServiceMock.assignPhysicalHost).toHaveBeenCalledWith({
      hostIds: ['h1', 'h2'],
      physicalHostName: 'truenas-scale',
    });
    expect(dialogRefMock.close).toHaveBeenCalled();

    const ungroupBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '[data-testid="ungroup-hosts-btn"]',
    );
    expect(ungroupBtn).not.toBeNull();
    ungroupBtn.click();

    expect(hostServiceMock.assignPhysicalHost).toHaveBeenCalledWith({
      hostIds: ['h1', 'h2'],
      physicalHostName: null,
    });
  });
});
