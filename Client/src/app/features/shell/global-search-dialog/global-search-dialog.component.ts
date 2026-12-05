import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatRippleModule } from '@angular/material/core';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router } from '@angular/router';
import { GlobalSearchHitDto } from '../../../core/models/observability.models';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';

@Component({
  imports: [
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressBarModule,
    MatRippleModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
})
export class GlobalSearchDialogComponent {
  private readonly telemetryService = inject(TelemetryService);
  private readonly router = inject(Router);
  private readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);

  protected readonly query = signal('');
  protected readonly isSearching = signal(false);
  protected readonly hits = signal<readonly GlobalSearchHitDto[]>([]);

  private debounceTimer: ReturnType<typeof setTimeout> | null = null;

  onQueryInput(event: Event): void {
    const val = (event.target as HTMLInputElement).value;
    this.query.set(val);

    if (this.debounceTimer !== null) {
      clearTimeout(this.debounceTimer);
    }

    const trimmed = val.trim();
    if (!trimmed) {
      this.hits.set([]);
      this.isSearching.set(false);
      return;
    }

    this.debounceTimer = setTimeout(() => {
      this.executeSearch(trimmed);
    }, 150);
  }

  executeSearch(q = this.query().trim()): void {
    if (!q) return;
    this.isSearching.set(true);
    this.telemetryService.globalSearch(q, 20).subscribe({
      next: (res) => {
        this.hits.set(res.hits);
        this.isSearching.set(false);
      },
      error: () => {
        this.isSearching.set(false);
      },
    });
  }

  openHit(hit: GlobalSearchHitDto): void {
    this.dialogRef.close();
    void this.router.navigateByUrl(hit.route);
  }

  clearQuery(): void {
    if (this.debounceTimer !== null) {
      clearTimeout(this.debounceTimer);
      this.debounceTimer = null;
    }
    this.query.set('');
    this.hits.set([]);
    this.isSearching.set(false);
  }
}
