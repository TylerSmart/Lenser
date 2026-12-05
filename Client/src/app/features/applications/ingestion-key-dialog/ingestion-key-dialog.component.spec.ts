import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { ApplicationService } from '../../../core/services/application/application.service';
import { IngestionKeyDialogComponent } from './ingestion-key-dialog.component';

describe('IngestionKeyDialogComponent', () => {
  let fixture: ComponentFixture<IngestionKeyDialogComponent>;
  let component: IngestionKeyDialogComponent;
  const mockAppService = {
    createIngestionKey: vi.fn().mockReturnValue(
      of({
        key: {
          id: 'k-1',
          applicationId: 'a-1',
          name: 'Prod Key',
          keyType: 0,
          keyPrefix: 'lns_in_1234',
          allowedOrigins: null,
          rateLimitRps: 200,
          revokedAt: null,
          lastUsedAt: null,
          createdAt: '2026-12-05T00:00:00Z',
        },
        plaintextKey: 'lns_in_abc123',
      }),
    ),
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [IngestionKeyDialogComponent],
      providers: [
        { provide: ApplicationService, useValue: mockAppService },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: MAT_DIALOG_DATA,
          useValue: { applicationId: 'a-1', applicationName: 'Demo' },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(IngestionKeyDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('generates and displays plaintext key after submission', () => {
    component['form'].patchValue({ name: 'Prod Key' });
    component.onSubmit();
    fixture.detectChanges();

    expect(component['createdKey']()?.plaintextKey).toBe('lns_in_abc123');
    const code = fixture.nativeElement.querySelector('[data-testid="created-ingestion-key"]');
    expect(code?.textContent?.trim()).toBe('lns_in_abc123');
  });
});
