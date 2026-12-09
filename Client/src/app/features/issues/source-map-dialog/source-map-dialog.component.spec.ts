import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { ApplicationService } from '../../../core/services/application/application.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { SourceMapDialogComponent } from './source-map-dialog.component';

describe('SourceMapDialogComponent', () => {
  it('uploads a source map payload', async () => {
    const mockIssues = {
      getSourceMaps: vi.fn().mockReturnValue(of([])),
      uploadSourceMap: vi.fn().mockReturnValue(
        of({
          id: 'sm-1',
          applicationId: 'a-1',
          applicationName: 'Lenser',
          appVersion: '1.0.0',
          minifiedFilePath: 'main.js',
          sha256Hash: 'abc',
          fileSizeBytes: 50,
          uploadedAt: '2026-12-05T00:00:00Z',
        }),
      ),
      deleteSourceMap: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [SourceMapDialogComponent],
      providers: [
        { provide: IssueService, useValue: mockIssues },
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
          provide: ApplicationService,
          useValue: {
            getApplications: vi.fn().mockReturnValue(of([{ id: 'a-1', name: 'Lenser' }])),
          },
        },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: MAT_DIALOG_DATA, useValue: { applicationId: 'a-1' } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<SourceMapDialogComponent> =
      TestBed.createComponent(SourceMapDialogComponent);
    fixture.detectChanges();

    fixture.componentInstance['form'].patchValue({
      applicationId: 'a-1',
      appVersion: '1.0.0',
      minifiedFilePath: 'main.js',
      sourceMapJson: '{"version":3,"sources":[],"mappings":""}',
    });
    fixture.componentInstance.onUpload();

    expect(mockIssues.uploadSourceMap).toHaveBeenCalled();
  });
});
