import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { SyntheticsService } from '../../../core/services/synthetics/synthetics.service';
import { MonitorDialogComponent } from './monitor-dialog.component';

describe('MonitorDialogComponent', () => {
  it('submits a new HTTP synthetic monitor', async () => {
    const createMonitor = vi.fn().mockReturnValue(of({ id: 'm-1', name: 'Health Check' }));
    const dialogRef = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [MonitorDialogComponent],
      providers: [
        { provide: SyntheticsService, useValue: { createMonitor, updateMonitor: vi.fn() } },
        {
          provide: ObservabilityContextService,
          useValue: { applications: signal([]) },
        },
        { provide: MAT_DIALOG_DATA, useValue: null },
        { provide: MatDialogRef, useValue: dialogRef },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<MonitorDialogComponent> =
      TestBed.createComponent(MonitorDialogComponent);
    fixture.detectChanges();

    fixture.componentInstance['form'].patchValue({
      name: 'Health Check',
      targetUrlOrHost: 'mock://up',
    });
    fixture.componentInstance.submit();

    expect(createMonitor).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Health Check',
        targetUrlOrHost: 'mock://up',
        monitorType: 0,
      }),
    );
    expect(dialogRef.close).toHaveBeenCalled();
  });
});
