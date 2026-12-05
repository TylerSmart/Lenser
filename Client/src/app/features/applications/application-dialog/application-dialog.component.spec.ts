import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';
import { ApplicationService } from '../../../core/services/application/application.service';
import { ApplicationDialogComponent } from './application-dialog.component';

describe('ApplicationDialogComponent', () => {
  let fixture: ComponentFixture<ApplicationDialogComponent>;
  let component: ApplicationDialogComponent;
  const mockAppService = {
    createApplication: vi.fn().mockReturnValue(of({ id: 'a-1', name: 'Demo' })),
    updateApplication: vi.fn().mockReturnValue(of({ id: 'a-1', name: 'Demo' })),
  };
  const mockDialogRef = { close: vi.fn() };

  beforeEach(async () => {
    mockAppService.createApplication.mockClear();
    mockDialogRef.close.mockClear();

    await TestBed.configureTestingModule({
      imports: [ApplicationDialogComponent],
      providers: [
        { provide: ApplicationService, useValue: mockAppService },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: null },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ApplicationDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates an application when submitted with valid data', () => {
    component['form'].patchValue({ name: 'WhereHouse API', environment: 0 });
    component.onSubmit();

    expect(mockAppService.createApplication).toHaveBeenCalledWith(
      expect.objectContaining({ name: 'WhereHouse API', environment: 0 }),
    );
    expect(mockDialogRef.close).toHaveBeenCalled();
  });
});
