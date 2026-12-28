import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import {
  ApplicationDto,
  SourceMapArtifactDto,
  formatAppVersion,
} from '../../../core/models/observability.models';
import { ApplicationService } from '../../../core/services/application/application.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';

export interface SourceMapDialogData {
  readonly applicationId?: string | null;
  readonly applicationIds?: readonly string[] | null;
}

@Component({
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatIconModule,
  ],
  selector: 'app-source-map-dialog',
  templateUrl: './source-map-dialog.component.html',
  styleUrl: './source-map-dialog.component.scss',
})
export class SourceMapDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly issueService = inject(IssueService);
  private readonly applicationService = inject(ApplicationService);
  private readonly authService = inject(AuthService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<SourceMapDialogComponent>);
  private readonly data = inject<SourceMapDialogData | null>(MAT_DIALOG_DATA, { optional: true });

  protected readonly formatVersion = formatAppVersion;

  protected readonly applications = signal<ApplicationDto[]>([]);
  protected readonly artifacts = signal<SourceMapArtifactDto[]>([]);
  protected readonly isUploading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly selectedFileName = signal<string | null>(null);
  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));

  protected readonly form = this.fb.nonNullable.group({
    applicationId: [this.data?.applicationId ?? '', [Validators.required]],
    appVersion: ['1.0.0', [Validators.required, Validators.maxLength(100)]],
    minifiedFilePath: ['main.js', [Validators.required, Validators.maxLength(500)]],
    sourceMapJson: ['', [Validators.required]],
  });

  constructor() {
    this.applicationService.getApplications().subscribe({
      next: (apps) => {
        this.applications.set(apps);
        if (!this.form.controls.applicationId.value && apps.length > 0) {
          this.form.patchValue({ applicationId: apps[0].id });
        }
      },
    });
    this.loadArtifacts();
  }

  loadArtifacts(): void {
    this.issueService.getSourceMaps(this.data?.applicationId, this.data?.applicationIds).subscribe({
      next: (items) => this.artifacts.set(items),
    });
  }

  async onFileSelected(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;

    this.selectedFileName.set(file.name);
    const text = await file.text();
    const inferredMinified = file.name.endsWith('.map') ? file.name.slice(0, -4) : file.name;
    this.form.patchValue({
      minifiedFilePath: inferredMinified,
      sourceMapJson: text,
    });
  }

  onUpload(): void {
    if (this.form.invalid || this.isUploading()) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    this.isUploading.set(true);
    this.errorMessage.set(null);

    this.issueService
      .uploadSourceMap({
        applicationId: raw.applicationId,
        appVersion: raw.appVersion.trim(),
        minifiedFilePath: raw.minifiedFilePath.trim(),
        sourceMapJson: raw.sourceMapJson,
      })
      .pipe(finalize(() => this.isUploading.set(false)))
      .subscribe({
        next: () => {
          this.snackBar.open('Source map uploaded and applied.', 'Close', { duration: 2500 });
          this.form.patchValue({ sourceMapJson: '' });
          this.selectedFileName.set(null);
          this.loadArtifacts();
        },
        error: (err) => this.errorMessage.set(apiErrorMessage(err, 'Failed to upload source map.')),
      });
  }

  deleteArtifact(id: string): void {
    this.issueService.deleteSourceMap(id).subscribe({
      next: () => this.loadArtifacts(),
    });
  }

  close(): void {
    this.dialogRef.close(true);
  }
}
