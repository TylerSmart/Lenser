import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { LogEntryDto } from '../../../core/models/observability.models';
import { LogDetailDialogComponent } from './log-detail-dialog.component';

describe('LogDetailDialogComponent', () => {
  it('renders structured log properties and emits filter result when filter chip clicked', async () => {
    const dialogRef = { close: vi.fn() };
    const log: LogEntryDto = {
      id: 'log-1',
      applicationId: 'app-1',
      applicationName: 'Orders API',
      sourceRole: 0,
      level: 4,
      category: 'OrdersService',
      message: 'Order ORD-42 failed payment',
      messageTemplate: 'Order {OrderId} failed {Reason}',
      propertiesJson: JSON.stringify({ OrderId: 'ORD-42', Reason: 'payment' }),
      traceId: '0123456789abcdef0123456789abcdef',
      spanId: '0123456789abcdef',
      appVersion: '2.1.0',
      timestamp: '2026-12-28T00:00:00Z',
    };

    await TestBed.configureTestingModule({
      imports: [LogDetailDialogComponent],
      providers: [
        provideRouter([]),
        { provide: MAT_DIALOG_DATA, useValue: log },
        { provide: MatDialogRef, useValue: dialogRef },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<LogDetailDialogComponent> =
      TestBed.createComponent(LogDetailDialogComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('ORD-42');
    expect(el.textContent).toContain('Order {OrderId} failed {Reason}');

    const filterChip = el.querySelector(
      '[data-testid="log-prop-filter-chip"]',
    ) as HTMLButtonElement;
    filterChip.click();
    expect(dialogRef.close).toHaveBeenCalledWith({ filterText: 'ORD-42' });
  });
});
