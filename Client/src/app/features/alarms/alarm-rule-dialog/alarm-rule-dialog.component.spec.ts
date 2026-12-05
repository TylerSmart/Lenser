import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { AlarmRuleDialogComponent } from './alarm-rule-dialog.component';

describe('AlarmRuleDialogComponent', () => {
  let fixture: ComponentFixture<AlarmRuleDialogComponent>;
  let mockAlarmService: { createRule: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockAlarmService = {
      createRule: vi.fn().mockReturnValue(of({ id: 'r-1', name: 'Probe Burst' })),
    };

    await TestBed.configureTestingModule({
      imports: [AlarmRuleDialogComponent],
      providers: [
        { provide: AlarmService, useValue: mockAlarmService },
        { provide: ObservabilityContextService, useValue: { applications: signal([]) } },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AlarmRuleDialogComponent);
    fixture.detectChanges();
  });

  it('creates an alarm rule when form is valid', () => {
    fixture.componentInstance['form'].patchValue({ name: 'Probe Burst' });
    fixture.componentInstance.submit();
    expect(mockAlarmService.createRule).toHaveBeenCalled();
  });
});
