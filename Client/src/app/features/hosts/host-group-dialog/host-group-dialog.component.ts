import { A11yModule } from '@angular/cdk/a11y';
import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { apiErrorMessage } from '../../../core/api/api-error';
import { HostNodeSummaryDto, formatHostRoleLabel } from '../../../core/models/observability.models';
import { HostService } from '../../../core/services/host/host.service';

export interface HostGroupDialogData {
  readonly allHosts: readonly HostNodeSummaryDto[];
  readonly preselectedHostIds?: readonly string[];
  readonly initialPhysicalHostName?: string | null;
}

@Component({
  imports: [
    A11yModule,
    DecimalPipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
  ],
  selector: 'app-host-group-dialog',
  templateUrl: './host-group-dialog.component.html',
  styleUrl: './host-group-dialog.component.scss',
})
export class HostGroupDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly hostService = inject(HostService);
  private readonly dialogRef = inject(MatDialogRef<HostGroupDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);
  protected readonly data = inject<HostGroupDialogData>(MAT_DIALOG_DATA);

  protected readonly formatRole = formatHostRoleLabel;
  protected readonly isSaving = signal(false);

  protected readonly sortedHosts = computed(() =>
    [...this.data.allHosts].sort((a, b) => {
      const labelA = a.applicationName || a.hostName;
      const labelB = b.applicationName || b.hostName;
      return labelA.localeCompare(labelB) || a.instanceId.localeCompare(b.instanceId);
    }),
  );

  protected readonly existingGroupNames = computed(() => {
    const names = new Map<string, string>();
    for (const h of this.data.allHosts) {
      const trimmed = h.physicalHostName?.trim();
      if (trimmed && !names.has(trimmed.toLowerCase())) {
        names.set(trimmed.toLowerCase(), trimmed);
      }
    }
    return Array.from(names.values()).sort((a, b) => a.localeCompare(b));
  });

  protected readonly selectedHostIds = signal<ReadonlySet<string>>(
    new Set(this.data.preselectedHostIds ?? []),
  );

  protected readonly hasGroupedSelection = computed(() => {
    const selected = this.selectedHostIds();
    return this.data.allHosts.some(
      (h) => selected.has(h.id) && Boolean(h.physicalHostName?.trim()),
    );
  });

  protected readonly form = this.fb.nonNullable.group({
    physicalHostName: [
      this.resolveInitialName(),
      [Validators.required, Validators.minLength(2), Validators.maxLength(256)],
    ],
  });

  private resolveInitialName(): string {
    const explicit = this.data.initialPhysicalHostName?.trim();
    if (explicit) {
      return explicit;
    }

    const preselected = new Set(this.data.preselectedHostIds ?? []);
    for (const h of this.data.allHosts) {
      if (preselected.has(h.id) && h.physicalHostName?.trim()) {
        return h.physicalHostName.trim();
      }
    }

    return '';
  }

  toggleHost(id: string, checked: boolean): void {
    this.selectedHostIds.update((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  selectAll(): void {
    this.selectedHostIds.set(new Set(this.data.allHosts.map((h) => h.id)));
  }

  clearSelection(): void {
    this.selectedHostIds.set(new Set());
  }

  applyExistingName(name: string): void {
    this.form.controls.physicalHostName.setValue(name);
    this.form.controls.physicalHostName.markAsDirty();
  }

  save(): void {
    if (this.form.invalid || this.selectedHostIds().size === 0 || this.isSaving()) {
      return;
    }

    this.isSaving.set(true);
    const physicalHostName = this.form.controls.physicalHostName.getRawValue().trim();
    this.hostService
      .assignPhysicalHost({
        hostIds: Array.from(this.selectedHostIds()),
        physicalHostName,
      })
      .subscribe({
        next: (result) => {
          this.isSaving.set(false);
          this.dialogRef.close(result);
        },
        error: (err) => {
          this.isSaving.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to group hosts.'), 'Close', {
            duration: 3200,
          });
        },
      });
  }

  ungroup(): void {
    if (this.selectedHostIds().size === 0 || this.isSaving()) {
      return;
    }

    this.isSaving.set(true);
    this.hostService
      .assignPhysicalHost({
        hostIds: Array.from(this.selectedHostIds()),
        physicalHostName: null,
      })
      .subscribe({
        next: (result) => {
          this.isSaving.set(false);
          this.dialogRef.close(result);
        },
        error: (err) => {
          this.isSaving.set(false);
          this.snackBar.open(apiErrorMessage(err, 'Failed to ungroup hosts.'), 'Close', {
            duration: 3200,
          });
        },
      });
  }
}
